using System.Text.Json;
using MyForest.Core.Blocking;

namespace MyForest.Core;

// Pedidos de la API (ver docs/api.md).
public sealed record PomodoroRequest(bool Activo, int TrabajoMin, int DescansoMin);
public sealed record StartRequest(Guid TareaId, Guid? TodoId, string? Especie, int? Minutos, string? Modo, PomodoroRequest? Pomodoro);
public sealed record TaskRequest(string? Name, string? ColorHex, string? IconName, int? DailyGoalMinutes, int? WeeklyGoalMinutes, bool? IsArchived);
public sealed record TodoRequest(string? Title, Guid? ProjectId);
public sealed record PassRequest(string CategoriaId, string Motivo);
public sealed record NoteRequest(string? Nota);
public sealed record BreakRequest(int Minutos);

/// Estado de lo que aplica el bloqueo en Windows; lo llena la app y se muestra tal cual.
public sealed class EnforcementStatus
{
    public bool HostsOk { get; set; } = true;
    public string? HostsError { get; set; }
    public bool DnsOk { get; set; } = true;
    public string? DnsError { get; set; }
    public long DnsQueries;
    public long DnsBlocked;
    public long ProcessesClosed;
}

public sealed class ServiceError(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

/// Núcleo de la app: datos, temporizador, reglas de bloqueo y pases de emergencia, con su
/// persistencia. Lo usan a la vez el servidor HTTP y el bucle de bloqueo, así que todo pasa por
/// un candado. No sabe nada de Windows: los efectos (hosts, DNS, procesos) los aplica la app a
/// partir de `CurrentBlockSet`.
public sealed class ForestService
{
    readonly object _lock = new();
    readonly string _dir;
    readonly FocusEngine _engine = new();
    readonly EmergencyPasses _passes = new();
    PersistedForestData _data;
    BlockConfig _config;
    PomodoroSession? _lastSession;
    DateTime _lastHeartbeat = DateTime.MinValue;

    public string DataPath => Path.Combine(_dir, "forest_data.json");
    public string BlockPath => Path.Combine(_dir, "bloqueo.json");
    public string ActivePath => Path.Combine(_dir, "sesion_activa.json");
    public string ActivePassesPath => Path.Combine(_dir, "sesion_activa_pases.json");
    public string PassLogPath => Path.Combine(_dir, "pases.jsonl");

    public ForestService(string dataDirectory, DateTime now)
    {
        _dir = dataDirectory;
        Directory.CreateDirectory(_dir);
        _data = Storage.Load(DataPath, () => new PersistedForestData());
        if (_data.Tasks.Count == 0) _data.Tasks = TaskItem.DefaultTasks();
        _config = Storage.Load(BlockPath, () => new BlockConfig());
        _config.Validate();
        if (!File.Exists(DataPath)) Storage.Save(DataPath, _data);
        if (!File.Exists(BlockPath)) Storage.Save(BlockPath, _config);

        var s = _data.Settings;
        _engine.Configure(s.DefaultFocusMinutes, s.TrackingMode == TrackingModeRaw.Stopwatch ? Mode.Stopwatch : Mode.Timer,
            s.PomodoroModeEnabled, s.PomodoroWorkMinutes, s.PomodoroBreakMinutes, s.SelectedSpecies);

        var active = Storage.Load<ActiveSessionState?>(ActivePath, () => null);
        if (active is not null)
        {
            var passes = Storage.Load(ActivePassesPath, () => new EmergencyPasses());
            _passes.Passes = passes.Passes;
            Record(_engine.Restore(active, now));
            if (_engine.Phase == Phase.Focusing) SaveActive(now);
        }
    }

    // ---------- Temporizador ----------

    /// Avanza el reloj. Devuelve la sesión si terminó en este paso (para avisar en la bandeja).
    public PomodoroSession? Tick(DateTime now)
    {
        lock (_lock)
        {
            var ended = Record(_engine.Tick(now));
            if (_engine.Phase == Phase.Focusing && now - _lastHeartbeat >= TimeSpan.FromSeconds(10)) SaveActive(now);
            return ended;
        }
    }

    public void Start(StartRequest r, DateTime now)
    {
        lock (_lock)
        {
            if (_engine.Phase == Phase.Focusing) throw new ServiceError("Ya hay una sesión de foco en curso.", 409);
            var task = _data.Tasks.FirstOrDefault(t => t.Id == r.TareaId && !t.IsArchived)
                       ?? throw new ServiceError("Elige un proyecto.");
            Guid? todoId = null;
            if (r.TodoId is { } tid)
            {
                var todo = _data.Todos.FirstOrDefault(t => t.Id == tid) ?? throw new ServiceError("Ese To-Do no existe.");
                if (todo.ProjectId != task.Id) throw new ServiceError("Ese To-Do es de otro proyecto.");
                todoId = tid;
            }
            var s = _data.Settings;
            var species = r.Especie is { } e && Species.All.Contains(e) ? e : s.SelectedSpecies;
            var mode = r.Modo == "stopwatch" ? Mode.Stopwatch : Mode.Timer;
            var minutes = Math.Clamp(r.Minutos ?? s.DefaultFocusMinutes, 1, 600);
            var pomo = r.Pomodoro ?? new PomodoroRequest(s.PomodoroModeEnabled, s.PomodoroWorkMinutes, s.PomodoroBreakMinutes);

            if (_engine.Phase == Phase.OnBreak) _engine.FinishBreak();
            _engine.Configure(minutes, mode, pomo.Activo, pomo.TrabajoMin, pomo.DescansoMin, species);
            s.SelectedSpecies = species;
            s.TrackingMode = mode == Mode.Stopwatch ? TrackingModeRaw.Stopwatch : TrackingModeRaw.Timer;
            s.DefaultFocusMinutes = minutes;
            s.PomodoroModeEnabled = pomo.Activo;
            s.PomodoroWorkMinutes = Math.Max(1, pomo.TrabajoMin);
            s.PomodoroBreakMinutes = Math.Max(1, pomo.DescansoMin);

            _engine.Start(task.Id, todoId, now);
            _passes.Reset();
            _lastSession = null;
            SaveData();
            SaveActive(now);
        }
    }

    /// Cancela sin marchitar dentro de la gracia; fuera de ella lanza 409 (hay que rendirse).
    public void Cancel()
    {
        lock (_lock)
        {
            if (_engine.Phase != Phase.Focusing) return;
            if (!_engine.CancelWithinGrace())
                throw new ServiceError("Pasó el periodo de gracia: si sales ahora el árbol se marchita.", 409);
            _passes.Reset();
            Storage.Delete(ActivePath);
            Storage.Delete(ActivePassesPath);
        }
    }

    public void GiveUp(DateTime now) { lock (_lock) Record(_engine.GiveUp(now)); }
    public void FinishStopwatch(DateTime now) { lock (_lock) Record(_engine.FinishStopwatch(now)); }
    public void ToggleWorkRest() { lock (_lock) _engine.ToggleWorkRest(); }
    public void StartBreak(int minutes, DateTime now) { lock (_lock) _engine.StartBreak(minutes, now); }
    public void FinishBreak() { lock (_lock) _engine.FinishBreak(); }

    PomodoroSession? Record(SessionOutcome? o)
    {
        if (o is null) return null;
        var todo = o.TodoId is { } id ? _data.Todos.FirstOrDefault(t => t.Id == id) : null;
        var note = o.Note;
        var used = _passes.Passes.Where(p => p.VenceEn is not null).ToList();
        if (used.Count > 0)
        {
            var detail = $"Pases de emergencia: {used.Count} ({string.Join("; ", used.Select(p => p.Motivo))})";
            note = note is null ? detail : $"{note}. {detail}";
        }
        var session = new PomodoroSession
        {
            TaskId = o.TaskId, TodoItemId = o.TodoId, TodoTitleSnapshot = todo?.Title, Species = o.Species,
            StartTime = o.Start, EndTime = o.End, PlannedDurationSeconds = o.Planned,
            ActualDurationSeconds = o.Actual, WorkDurationSeconds = o.Work, BreakDurationSeconds = o.Break,
            WasPomodoroMode = o.WasPomodoro, Status = o.Status, Note = note,
        };
        _data.Sessions.Add(session);
        _lastSession = session;
        _passes.Reset();
        SaveData();
        Storage.Delete(ActivePath);
        Storage.Delete(ActivePassesPath);
        return session;
    }

    public void SetNote(Guid sessionId, string? note)
    {
        lock (_lock)
        {
            var s = _data.Sessions.FirstOrDefault(x => x.Id == sessionId) ?? throw new ServiceError("Esa sesión no existe.", 404);
            s.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            SaveData();
        }
    }

    // ---------- Proyectos y To-Do (misma lógica que ForestStore.swift) ----------

    public void AddTask(TaskRequest r)
    {
        lock (_lock)
        {
            var daily = Math.Max(15, r.DailyGoalMinutes ?? 100);
            _data.Tasks.Add(new TaskItem
            {
                Name = string.IsNullOrWhiteSpace(r.Name) ? "Nuevo Proyecto" : r.Name.Trim(),
                ColorHex = r.ColorHex ?? "#2ECC71", IconName = r.IconName ?? "leaf.fill",
                DailyGoalMinutes = daily, WeeklyGoalMinutes = Math.Max(25, r.WeeklyGoalMinutes ?? Math.Max(150, daily * 5)),
            });
            SaveData();
        }
    }

    public void UpdateTask(Guid id, TaskRequest r)
    {
        lock (_lock)
        {
            var t = _data.Tasks.FirstOrDefault(x => x.Id == id) ?? throw new ServiceError("Ese proyecto no existe.", 404);
            if (!string.IsNullOrWhiteSpace(r.Name)) t.Name = r.Name.Trim();
            if (r.ColorHex is not null) t.ColorHex = r.ColorHex;
            if (r.IconName is not null) t.IconName = r.IconName;
            if (r.DailyGoalMinutes is { } d) t.DailyGoalMinutes = Math.Max(1, d);
            if (r.WeeklyGoalMinutes is { } w) t.WeeklyGoalMinutes = Math.Max(1, w);
            if (r.IsArchived is { } a)
            {
                if (a && _data.Tasks.Count(x => !x.IsArchived) <= 1 && !t.IsArchived)
                    throw new ServiceError("Tiene que quedar al menos un proyecto activo.");
                t.IsArchived = a;
            }
            SaveData();
        }
    }

    public void DeleteTask(Guid id)
    {
        lock (_lock)
        {
            if (_engine.Phase == Phase.Focusing && _engine.TaskId == id)
                throw new ServiceError("No se puede borrar el proyecto de la sesión en curso.", 409);
            var active = _data.Tasks.Where(t => !t.IsArchived).ToList();
            if (active.Count <= 1 && active.Any(t => t.Id == id))
                throw new ServiceError("Tiene que quedar al menos un proyecto activo.");
            _data.Tasks.RemoveAll(t => t.Id == id);
            var fallback = _data.Tasks.FirstOrDefault(t => !t.IsArchived)?.Id;
            if (fallback is { } f)
                foreach (var todo in _data.Todos.Where(t => t.ProjectId == id)) todo.ProjectId = f;
            SaveData();
        }
    }

    public void AddTodo(TodoRequest r, DateTime now)
    {
        lock (_lock)
        {
            var title = r.Title?.Trim();
            if (string.IsNullOrEmpty(title)) throw new ServiceError("El To-Do necesita un título.");
            var project = r.ProjectId is { } p && _data.Tasks.Any(t => t.Id == p)
                ? p
                : _data.Tasks.First(t => !t.IsArchived).Id;
            _data.Todos.Add(new TodoItem { Title = title, ProjectId = project, CreatedAt = now });
            SaveData();
        }
    }

    public void UpdateTodo(Guid id, TodoRequest r)
    {
        lock (_lock)
        {
            var todo = _data.Todos.FirstOrDefault(t => t.Id == id) ?? throw new ServiceError("Ese To-Do no existe.", 404);
            if (!string.IsNullOrWhiteSpace(r.Title)) todo.Title = r.Title.Trim();
            if (r.ProjectId is { } p && _data.Tasks.Any(t => t.Id == p)) todo.ProjectId = p;
            SaveData();
        }
    }

    public void ToggleTodo(Guid id, DateTime now)
    {
        lock (_lock)
        {
            var todo = _data.Todos.FirstOrDefault(t => t.Id == id) ?? throw new ServiceError("Ese To-Do no existe.", 404);
            todo.IsCompleted = !todo.IsCompleted;
            todo.CompletedAt = todo.IsCompleted ? now : null;
            SaveData();
        }
    }

    public void DeleteTodo(Guid id)
    {
        lock (_lock)
        {
            if (_engine.Phase == Phase.Focusing && _engine.TodoId == id)
                throw new ServiceError("No se puede borrar el To-Do de la sesión en curso.", 409);
            _data.Todos.RemoveAll(t => t.Id == id);
            SaveData();
        }
    }

    public void ClearCompletedTodos()
    {
        lock (_lock)
        {
            _data.Todos.RemoveAll(t => t.IsCompleted && !(_engine.Phase == Phase.Focusing && _engine.TodoId == t.Id));
            SaveData();
        }
    }

    // ---------- Bloqueo ----------

    public bool FocusBlocking => _engine.Phase == Phase.Focusing &&
                                 (_engine.SubPhase == SubPhase.Working || _config.BloquearEnDescansoPomodoro || !_engine.PomodoroEnabled);

    public BlockSet CurrentBlockSet(DateTime now)
    {
        lock (_lock) return BlockPolicy.Compute(_config, FocusBlocking, _passes.ActiveCategories(now));
    }

    public BlockConfig GetRules() { lock (_lock) return Clone(_config); }

    public void SetRules(BlockConfig config)
    {
        lock (_lock)
        {
            if (_engine.Phase == Phase.Focusing)
                throw new ServiceError("Las reglas no se aflojan a mitad de sesión. Cámbialas al terminar.", 409);
            if (config.Validate() is { } error) throw new ServiceError(error);
            _config = config;
            Storage.Save(BlockPath, _config);
        }
    }

    public EmergencyPass RequestPass(PassRequest r, DateTime now)
    {
        lock (_lock)
        {
            if (!FocusBlocking) throw new ServiceError("No hay bloqueo activo: no hace falta un pase.", 409);
            var (pass, error) = _passes.Request(_config, r.CategoriaId, r.Motivo ?? "", now);
            if (error is not null) throw new ServiceError(error, 409);
            File.AppendAllText(PassLogPath, JsonSerializer.Serialize(new
            {
                pedidoEn = Json.FormatDate(now), categoria = r.CategoriaId, motivo = pass!.Motivo,
            }, new JsonSerializerOptions()) + Environment.NewLine);
            SaveActive(now);
            return pass;
        }
    }

    public void ConfirmPass(Guid id, DateTime now)
    {
        lock (_lock)
        {
            if (_passes.Confirm(_config, id, now) is { } error) throw new ServiceError(error, 409);
            SaveActive(now);
        }
    }

    // ---------- Vistas para la API ----------

    public PersistedForestData Data() { lock (_lock) return Clone(_data); }

    public object State(DateTime now, EnforcementStatus enforcement)
    {
        lock (_lock)
        {
            var e = _engine;
            var focusing = e.Phase == Phase.Focusing;
            return new
            {
                ahora = now,
                fase = e.Phase switch { Phase.Focusing => "focusing", Phase.OnBreak => "onBreak", _ => "idle" },
                subfase = e.SubPhase == SubPhase.Working ? "working" : "resting",
                modo = e.Mode == Mode.Stopwatch ? "stopwatch" : "timer",
                pomodoro = new
                {
                    activo = e.PomodoroEnabled, trabajoMin = e.WorkMinutes, descansoMin = e.BreakMinutes,
                    bloqueRestanteSeg = focusing && e.PomodoroEnabled ? e.PomodoroBlockRemaining : 0,
                },
                tareaId = focusing ? e.TaskId : (Guid?)null,
                todoId = focusing ? e.TodoId : null,
                especie = e.Species,
                minutos = e.SelectedMinutes,
                totalSeg = e.TotalSeconds,
                transcurridoSeg = e.Elapsed,
                restanteSeg = e.Remaining,
                progreso = e.Progress,
                etapa = e.Stage(_lastSession),
                enGracia = e.InGrace,
                graciaRestanteSeg = e.GraceRemaining,
                ultimaSesion = _lastSession is null ? null : Clone(_lastSession),
                bloqueo = new
                {
                    activo = FocusBlocking,
                    categorias = Clone(_config.Categorias),
                    pases = _passes.Passes.Select(p => new
                    {
                        p.Id, p.CategoriaId, p.Motivo, estado = p.State(now), p.DisponibleEn, p.VenceEn,
                    }).ToList(),
                    pasesRestantes = _passes.Remaining(_config),
                    esperaSeg = _config.EsperaSeg,
                    duracionPaseMin = _config.DuracionPaseMin,
                    motivoMinimo = _config.MotivoMinimo,
                    hosts = new { ok = enforcement.HostsOk, error = enforcement.HostsError },
                    dns = new
                    {
                        ok = enforcement.DnsOk, error = enforcement.DnsError,
                        consultas = Interlocked.Read(ref enforcement.DnsQueries),
                        bloqueadas = Interlocked.Read(ref enforcement.DnsBlocked),
                    },
                    procesosCerrados = Interlocked.Read(ref enforcement.ProcessesClosed),
                },
            };
        }
    }

    /// Texto corto para el ícono de la bandeja ("🌲 24:59"), o vacío en reposo.
    public string TrayLabel()
    {
        lock (_lock)
        {
            return _engine.Phase switch
            {
                Phase.Focusing when _engine.Mode == Mode.Stopwatch => "🌲 " + Clock(_engine.Elapsed),
                Phase.Focusing => (_engine.SubPhase == SubPhase.Resting ? "☕ " : "🌲 ") + Clock(_engine.Remaining),
                Phase.OnBreak => "☕ " + Clock(_engine.Remaining),
                _ => "",
            };
        }
    }

    public bool IsFocusing { get { lock (_lock) return _engine.Phase == Phase.Focusing; } }

    public static string Clock(int seconds)
    {
        seconds = Math.Max(0, seconds);
        return seconds >= 3600
            ? $"{seconds / 3600:00}:{seconds % 3600 / 60:00}:{seconds % 60:00}"
            : $"{seconds / 60:00}:{seconds % 60:00}";
    }

    void SaveData() => Storage.Save(DataPath, _data);

    void SaveActive(DateTime now)
    {
        _lastHeartbeat = now;
        if (_engine.Snapshot(now) is not { } snap) return;
        Storage.Save(ActivePath, snap);
        Storage.Save(ActivePassesPath, _passes);
    }

    static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json.Options), Json.Options)!;
}
