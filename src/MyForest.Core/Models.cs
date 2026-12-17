using System.Text.Json.Serialization;

namespace MyForest.Core;

// Modelos con los mismos nombres de campo que `Sources/MyForest/Models/Models.swift` de la versión
// macOS original (github.com/mglambert/myforest), para que `forest_data.json` se pueda copiar
// entre esa versión y esta. Los enums de Swift viajan como
// sus `rawValue` (cadenas), por eso aquí son `string` con constantes.

public static class Species
{
    public const string Pine = "pine", Oak = "oak", Sakura = "sakura", Bamboo = "bamboo", Lemon = "lemon", Cedar = "cedar";
    public static readonly string[] All = [Pine, Oak, Sakura, Bamboo, Lemon, Cedar];
}

public static class SessionStatus
{
    public const string Completed = "completed", Withered = "withered";
}

public static class TrackingModeRaw
{
    // `TrackingMode.rawValue` en Swift.
    public const string Timer = "Temporizador", Stopwatch = "Cronómetro";
}

public sealed class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string ColorHex { get; set; } = "#2ECC71";
    public string IconName { get; set; } = "leaf.fill";
    public int DailyGoalMinutes { get; set; } = 100;
    public int WeeklyGoalMinutes { get; set; } = 500;
    public bool IsArchived { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public static List<TaskItem> DefaultTasks() =>
    [
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Name = "Programación", ColorHex = "#2ECC71",
                IconName = "chevron.left.forwardslash.chevron.right", DailyGoalMinutes = 100, WeeklyGoalMinutes = 500 },
        new() { Id = Guid.Parse("22222222-2222-2222-2222-222222222222"), Name = "Diseño UI", ColorHex = "#3498DB",
                IconName = "paintbrush.pointed.fill", DailyGoalMinutes = 75, WeeklyGoalMinutes = 350 },
        new() { Id = Guid.Parse("33333333-3333-3333-3333-333333333333"), Name = "Estudio & Lectura", ColorHex = "#F39C12",
                IconName = "book.closed.fill", DailyGoalMinutes = 50, WeeklyGoalMinutes = 250 },
        new() { Id = Guid.Parse("44444444-4444-4444-4444-444444444444"), Name = "Trabajo Profundo", ColorHex = "#9B59B6",
                IconName = "laptopcomputer", DailyGoalMinutes = 100, WeeklyGoalMinutes = 500 },
    ];
}

public sealed class TodoItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public Guid ProjectId { get; set; }
    public bool IsCompleted { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

public sealed class PomodoroSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TaskId { get; set; }
    public Guid? TodoItemId { get; set; }
    public string? TodoTitleSnapshot { get; set; }
    public string Species { get; set; } = Core.Species.Pine;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public int PlannedDurationSeconds { get; set; }
    public int ActualDurationSeconds { get; set; }
    public int WorkDurationSeconds { get; set; }
    public int BreakDurationSeconds { get; set; }
    public bool WasPomodoroMode { get; set; }
    public string Status { get; set; } = SessionStatus.Completed;
    public string? Note { get; set; }
}

public sealed class ForestSettings
{
    public string TrackingMode { get; set; } = TrackingModeRaw.Timer;
    public int DefaultFocusMinutes { get; set; } = 60;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public bool PomodoroModeEnabled { get; set; }
    public int PomodoroWorkMinutes { get; set; } = 25;
    public int PomodoroBreakMinutes { get; set; } = 5;
    public bool SoundEnabled { get; set; } = true;
    public bool BreakSoundEnabled { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public string SelectedSpecies { get; set; } = Core.Species.Pine;
}

public sealed class PersistedForestData
{
    public List<TaskItem> Tasks { get; set; } = TaskItem.DefaultTasks();
    public List<PomodoroSession> Sessions { get; set; } = [];
    public List<TodoItem> Todos { get; set; } = [];
    public ForestSettings Settings { get; set; } = new();

    // Swift ignora claves desconocidas al leer; aquí se conservan para no borrarlas al reescribir.
    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; set; }
}
