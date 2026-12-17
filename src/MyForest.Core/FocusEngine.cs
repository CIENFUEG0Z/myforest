namespace MyForest.Core;

public enum Phase { Idle, Focusing, OnBreak }
public enum SubPhase { Working, Resting }
public enum Mode { Timer, Stopwatch }

/// Resultado de una sesión de foco que terminó (completada o marchita). `ForestService` lo
/// convierte en `PomodoroSession`.
public sealed record SessionOutcome(
    string Status, DateTime Start, DateTime End, int Planned, int Actual, int Work, int Break,
    bool WasPomodoro, Guid TaskId, Guid? TodoId, string Species, string? Note);

/// Estado de una sesión en curso, persistido cada pocos segundos para sobrevivir a un reinicio
/// de la app. `LastSeen` es el latido: si la app estuvo cerrada más de `FocusEngine.MaxDowntime`,
/// la sesión se da por abandonada.
public sealed class ActiveSessionState
{
    public Phase Phase { get; set; }
    public SubPhase SubPhase { get; set; }
    public Mode Mode { get; set; }
    public bool PomodoroEnabled { get; set; }
    public int WorkMinutes { get; set; }
    public int BreakMinutes { get; set; }
    public Guid TaskId { get; set; }
    public Guid? TodoId { get; set; }
    public string Species { get; set; } = Core.Species.Pine;
    public int TotalSeconds { get; set; }
    public int Elapsed { get; set; }
    public int ElapsedWork { get; set; }
    public int ElapsedBreak { get; set; }
    public int BlockElapsed { get; set; }
    public DateTime SessionStart { get; set; }
    public DateTime LastSeen { get; set; }
}

/// Máquina de estados del temporizador, traducida de `ForestStore.swift` de la versión macOS original: temporizador o
/// cronómetro, Pomodoro opcional, 10 s de gracia para cancelar sin marchitar y descanso aparte.
/// No es thread-safe: `ForestService` la usa bajo su candado. El tiempo avanza por reloj de pared
/// (`now - SessionStart`), así que un `Tick` tardío o una suspensión no pierden segundos.
public sealed class FocusEngine
{
    public const int GracePeriodSeconds = 10;
    public const int StopwatchLimitSeconds = 10 * 3600;
    public static readonly TimeSpan MaxDowntime = TimeSpan.FromMinutes(2);

    public Phase Phase { get; private set; } = Phase.Idle;
    public SubPhase SubPhase { get; private set; } = SubPhase.Working;
    public Mode Mode { get; private set; } = Mode.Timer;
    public bool PomodoroEnabled { get; private set; }
    public int WorkMinutes { get; private set; } = 25;
    public int BreakMinutes { get; private set; } = 5;
    public Guid TaskId { get; private set; }
    public Guid? TodoId { get; private set; }
    public string Species { get; private set; } = Core.Species.Pine;
    public int SelectedMinutes { get; private set; } = 60;
    public int TotalSeconds { get; private set; } = 3600;
    public int Elapsed { get; private set; }
    public int ElapsedWork { get; private set; }
    public int ElapsedBreak { get; private set; }
    public int BlockElapsed { get; private set; }
    public DateTime? SessionStart { get; private set; }

    public int Remaining => Math.Max(0, TotalSeconds - Elapsed);
    public bool InGrace => Phase == Phase.Focusing && Elapsed < GracePeriodSeconds;
    public int GraceRemaining => InGrace ? GracePeriodSeconds - Elapsed : 0;

    public double Progress => Phase switch
    {
        Phase.Idle => 0,
        _ => TotalSeconds > 0 ? Math.Clamp((double)Elapsed / TotalSeconds, 0, 1) : 0,
    };

    /// Etapa del árbol en curso. En cronómetro madura en la primera hora, como en Swift.
    public string Stage(PomodoroSession? last)
    {
        return Phase switch
        {
            Phase.Idle => last?.Status == SessionStatus.Withered ? "withered" : "sapling",
            Phase.Focusing when Mode == Mode.Stopwatch =>
                StageFrom(Math.Min(1.0, Elapsed / Math.Max(1.0, Math.Min(TotalSeconds, 3600)))),
            Phase.Focusing => StageFrom(Progress),
            _ => "matureTree",
        };
    }

    public static string StageFrom(double progress) => Math.Clamp(progress, 0, 1) switch
    {
        < 0.15 => "seed",
        < 0.40 => "sprout",
        < 0.70 => "sapling",
        < 0.999 => "youngTree",
        _ => "matureTree",
    };

    public int PomodoroBlockRemaining
    {
        get
        {
            var limit = (SubPhase == SubPhase.Working ? WorkMinutes : BreakMinutes) * 60;
            return Math.Min(Remaining, Math.Max(0, limit - BlockElapsed));
        }
    }

    public void Configure(int selectedMinutes, Mode mode, bool pomodoro, int workMinutes, int breakMinutes, string species)
    {
        if (Phase != Phase.Idle) return;
        SelectedMinutes = Math.Clamp(selectedMinutes, 1, 600);
        Mode = mode;
        PomodoroEnabled = pomodoro;
        WorkMinutes = Math.Max(1, workMinutes);
        BreakMinutes = Math.Max(1, breakMinutes);
        Species = species;
        ResetCounters();
    }

    public void Start(Guid taskId, Guid? todoId, DateTime now)
    {
        TaskId = taskId;
        TodoId = todoId;
        var duration = Mode == Mode.Stopwatch ? StopwatchLimitSeconds : SelectedMinutes * 60;
        TotalSeconds = Math.Clamp(duration, 1, StopwatchLimitSeconds);
        Elapsed = ElapsedWork = ElapsedBreak = BlockElapsed = 0;
        SubPhase = SubPhase.Working;
        SessionStart = now;
        Phase = Phase.Focusing;
    }

    /// Avanza hasta `now`. Devuelve el resultado si la sesión de foco se completó en este paso.
    public SessionOutcome? Tick(DateTime now)
    {
        if (Phase == Phase.Idle || SessionStart is null) return null;
        var target = (int)Math.Floor((now - SessionStart.Value).TotalSeconds);
        return Advance(target - Elapsed, now);
    }

    SessionOutcome? Advance(int seconds, DateTime now)
    {
        var step = Math.Min(Math.Max(0, seconds), TotalSeconds - Elapsed);
        if (step <= 0 && Remaining > 0) return null;

        if (Phase == Phase.Focusing && PomodoroEnabled)
        {
            var rem = step;
            var workLimit = Math.Max(1, WorkMinutes * 60);
            var breakLimit = Math.Max(1, BreakMinutes * 60);
            while (rem > 0)
            {
                var limit = SubPhase == SubPhase.Working ? workLimit : breakLimit;
                var chunk = Math.Min(rem, Math.Max(1, limit - BlockElapsed));
                if (SubPhase == SubPhase.Working) ElapsedWork += chunk; else ElapsedBreak += chunk;
                Elapsed += chunk;
                BlockElapsed += chunk;
                rem -= chunk;
                if (BlockElapsed >= limit && Elapsed < TotalSeconds)
                {
                    SubPhase = SubPhase == SubPhase.Working ? SubPhase.Resting : SubPhase.Working;
                    BlockElapsed = 0;
                }
            }
        }
        else if (Phase == Phase.Focusing)
        {
            if (SubPhase == SubPhase.Working) ElapsedWork += step; else ElapsedBreak += step;
            Elapsed += step;
            BlockElapsed += step;
        }
        else
        {
            Elapsed = Math.Min(TotalSeconds, Elapsed + step);
        }

        if (Remaining > 0) return null;
        if (Phase == Phase.Focusing) return Complete(now);
        FinishBreak();
        return null;
    }

    /// Dentro de la gracia cancela sin registrar nada y devuelve `true`; fuera, no hace nada y
    /// devuelve `false` (hay que confirmar con `GiveUp`).
    public bool CancelWithinGrace()
    {
        if (!InGrace) return false;
        ToIdle();
        return true;
    }

    public SessionOutcome? GiveUp(DateTime now)
    {
        if (Phase != Phase.Focusing) return null;
        Tick(now);
        if (Phase != Phase.Focusing) return null; // se completó justo ahora
        var start = SessionStart ?? now.AddSeconds(-Elapsed);
        var actual = Math.Max(1, Elapsed);
        var outcome = new SessionOutcome(SessionStatus.Withered, start, now,
            Mode == Mode.Stopwatch ? actual : TotalSeconds, actual, ElapsedWork, ElapsedBreak,
            PomodoroEnabled, TaskId, TodoId, Species, "Sesión abandonada");
        ToIdle();
        return outcome;
    }

    public SessionOutcome? FinishStopwatch(DateTime now)
    {
        if (Phase != Phase.Focusing || Mode != Mode.Stopwatch) return null;
        Tick(now);
        return Phase == Phase.Focusing ? Complete(now) : null;
    }

    SessionOutcome Complete(DateTime now)
    {
        var recorded = Mode == Mode.Stopwatch ? Math.Min(StopwatchLimitSeconds, Math.Max(1, Elapsed)) : TotalSeconds;
        var start = SessionStart ?? now.AddSeconds(-recorded);
        var work = ElapsedWork + ElapsedBreak == recorded ? ElapsedWork : Math.Max(0, recorded - ElapsedBreak);
        var outcome = new SessionOutcome(SessionStatus.Completed, start, now, recorded, recorded, work, ElapsedBreak,
            PomodoroEnabled, TaskId, TodoId, Species, null);
        ToIdle();
        return outcome;
    }

    public void ToggleWorkRest()
    {
        if (Phase != Phase.Focusing || PomodoroEnabled) return;
        SubPhase = SubPhase == SubPhase.Working ? SubPhase.Resting : SubPhase.Working;
        BlockElapsed = 0;
    }

    public void StartBreak(int minutes, DateTime now)
    {
        if (Phase == Phase.Focusing) return;
        Phase = Phase.OnBreak;
        TotalSeconds = Math.Max(60, minutes * 60);
        Elapsed = 0;
        SessionStart = now;
    }

    public void FinishBreak()
    {
        if (Phase == Phase.OnBreak) ToIdle();
    }

    void ToIdle()
    {
        Phase = Phase.Idle;
        SubPhase = SubPhase.Working;
        SessionStart = null;
        ResetCounters();
    }

    void ResetCounters()
    {
        Elapsed = ElapsedWork = ElapsedBreak = BlockElapsed = 0;
        TotalSeconds = Mode == Mode.Stopwatch ? StopwatchLimitSeconds : SelectedMinutes * 60;
    }

    public ActiveSessionState? Snapshot(DateTime now) => Phase == Phase.Focusing && SessionStart is { } start
        ? new ActiveSessionState
        {
            Phase = Phase, SubPhase = SubPhase, Mode = Mode, PomodoroEnabled = PomodoroEnabled,
            WorkMinutes = WorkMinutes, BreakMinutes = BreakMinutes, TaskId = TaskId, TodoId = TodoId,
            Species = Species, TotalSeconds = TotalSeconds, Elapsed = Elapsed, ElapsedWork = ElapsedWork,
            ElapsedBreak = ElapsedBreak, BlockElapsed = BlockElapsed, SessionStart = start, LastSeen = now,
        }
        : null;

    /// Retoma una sesión guardada. Si la app estuvo cerrada más de `MaxDowntime`, devuelve la
    /// sesión marchita (cerrar la app no sirve para saltarse el bloqueo); si no, la sesión sigue
    /// y avanza por reloj de pared (y puede completarse en este mismo paso).
    public SessionOutcome? Restore(ActiveSessionState s, DateTime now)
    {
        Mode = s.Mode;
        PomodoroEnabled = s.PomodoroEnabled;
        WorkMinutes = s.WorkMinutes;
        BreakMinutes = s.BreakMinutes;
        Species = s.Species;
        TaskId = s.TaskId;
        TodoId = s.TodoId;
        TotalSeconds = s.TotalSeconds;
        Elapsed = s.Elapsed;
        ElapsedWork = s.ElapsedWork;
        ElapsedBreak = s.ElapsedBreak;
        BlockElapsed = s.BlockElapsed;
        SubPhase = s.SubPhase;
        SessionStart = s.SessionStart;
        Phase = Phase.Focusing;

        if (now - s.LastSeen <= MaxDowntime) return Tick(now);

        var actual = Math.Max(1, Math.Min(Elapsed, TotalSeconds));
        var outcome = new SessionOutcome(SessionStatus.Withered, s.SessionStart, s.LastSeen,
            Mode == Mode.Stopwatch ? actual : TotalSeconds, actual, ElapsedWork, ElapsedBreak,
            PomodoroEnabled, TaskId, TodoId, Species, "La app estuvo cerrada durante la sesión");
        ToIdle();
        return outcome;
    }
}
