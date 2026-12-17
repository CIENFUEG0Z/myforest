using System.Text.Json;
using MyForest.Core.Blocking;

namespace MyForest.Core.Tests;

public sealed class ForestServiceTests : IDisposable
{
    static readonly DateTime T0 = new(2026, 12, 17, 15, 0, 0, DateTimeKind.Utc);
    static readonly Guid Programacion = Guid.Parse("11111111-1111-1111-1111-111111111111");
    readonly string _dir = Path.Combine(Path.GetTempPath(), "myforest-tests-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Reads_and_writes_the_macos_file_format()
    {
        Directory.CreateDirectory(_dir);
        // Como lo escribe el JSONEncoder de Swift: fechas sin fracción, UUID en mayúsculas.
        const string swift = """
        {
          "sessions" : [ {
            "actualDurationSeconds" : 1500, "breakDurationSeconds" : 0,
            "endTime" : "2026-11-30T15:25:00Z", "id" : "AAAAAAAA-0000-0000-0000-000000000001",
            "plannedDurationSeconds" : 1500, "species" : "sakura", "startTime" : "2026-11-30T15:00:00Z",
            "status" : "completed", "taskId" : "11111111-1111-1111-1111-111111111111",
            "wasPomodoroMode" : false, "workDurationSeconds" : 1500
          } ],
          "settings" : { "selectedSpecies" : "sakura", "trackingMode" : "Cronómetro" },
          "tasks" : [ { "colorHex" : "#2ECC71", "id" : "11111111-1111-1111-1111-111111111111", "name" : "Programación" } ],
          "todos" : [ ]
        }
        """;
        File.WriteAllText(Path.Combine(_dir, "forest_data.json"), swift);

        var forest = new ForestService(_dir, T0);
        var data = forest.Data();
        Assert.Single(data.Sessions);
        Assert.Equal("sakura", data.Sessions[0].Species);
        Assert.Equal(new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc), data.Sessions[0].StartTime);
        Assert.Equal(TrackingModeRaw.Stopwatch, data.Settings.TrackingMode);
        Assert.Equal(60, data.Settings.DefaultFocusMinutes); // ausente → valor por defecto de Swift

        forest.AddTodo(new TodoRequest("Escribir README", Programacion), T0);
        var written = File.ReadAllText(Path.Combine(_dir, "forest_data.json"));
        Assert.Contains("\"startTime\": \"2026-11-30T15:00:00Z\"", written);
        Assert.Contains("\"projectId\": \"11111111-1111-1111-1111-111111111111\"", written);
        Assert.DoesNotContain("\"todoItemId\"", written); // nil se omite, como en Swift
    }

    [Fact]
    public void Corrupt_data_is_set_aside_not_overwritten()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "forest_data.json"), "{ esto no es json");
        _ = new ForestService(_dir, T0);
        Assert.Single(Directory.GetFiles(_dir, "forest_data.corrupto-*.json"));
    }

    [Fact]
    public void Focus_session_blocks_until_it_ends_and_plants_a_tree()
    {
        var forest = new ForestService(_dir, T0);
        Assert.True(forest.CurrentBlockSet(T0).IsEmpty);

        forest.Start(new StartRequest(Programacion, null, "pine", 25, "timer", null), T0);
        Assert.True(forest.CurrentBlockSet(T0.AddMinutes(1)).IsBlockedHost("www.instagram.com"));

        var ended = forest.Tick(T0.AddMinutes(25));
        Assert.Equal(SessionStatus.Completed, ended!.Status);
        Assert.True(forest.CurrentBlockSet(T0.AddMinutes(25)).IsEmpty);
        Assert.Single(forest.Data().Sessions);
    }

    [Fact]
    public void Rules_cannot_be_loosened_during_a_session()
    {
        var forest = new ForestService(_dir, T0);
        forest.Start(new StartRequest(Programacion, null, null, 25, "timer", null), T0);
        var rules = forest.GetRules();
        rules.Categorias.ForEach(c => c.Nivel = Level.Allowed);
        var error = Assert.Throws<ServiceError>(() => forest.SetRules(rules));
        Assert.Equal(409, error.Status);
    }

    [Fact]
    public void Cancel_after_grace_is_refused()
    {
        var forest = new ForestService(_dir, T0);
        forest.Start(new StartRequest(Programacion, null, null, 25, "timer", null), T0);
        forest.Tick(T0.AddSeconds(30));
        Assert.Equal(409, Assert.Throws<ServiceError>(forest.Cancel).Status);
        forest.GiveUp(T0.AddSeconds(31));
        Assert.Equal(SessionStatus.Withered, forest.Data().Sessions.Single().Status);
    }

    [Fact]
    public void Used_passes_are_written_in_the_session_note()
    {
        var forest = new ForestService(_dir, T0);
        forest.Start(new StartRequest(Programacion, null, null, 25, "timer", null), T0);
        var pass = forest.RequestPass(new PassRequest("video", "Necesito ver el tutorial del ramo"), T0.AddMinutes(1));
        forest.ConfirmPass(pass.Id, T0.AddMinutes(2).AddSeconds(1));
        Assert.False(forest.CurrentBlockSet(T0.AddMinutes(3)).IsBlockedHost("youtube.com"));

        forest.Tick(T0.AddMinutes(25));
        Assert.Contains("tutorial del ramo", forest.Data().Sessions.Single().Note);
        Assert.Single(File.ReadAllLines(forest.PassLogPath));
    }

    [Fact]
    public void Session_survives_a_quick_restart_but_not_a_long_one()
    {
        var forest = new ForestService(_dir, T0);
        forest.Start(new StartRequest(Programacion, null, null, 25, "timer", null), T0);
        forest.Tick(T0.AddMinutes(3));

        var quick = new ForestService(_dir, T0.AddMinutes(4));
        Assert.True(quick.IsFocusing);
        Assert.False(quick.CurrentBlockSet(T0.AddMinutes(4)).IsEmpty);

        var late = new ForestService(_dir, T0.AddMinutes(30));
        Assert.False(late.IsFocusing);
        Assert.Equal(SessionStatus.Withered, late.Data().Sessions.Single().Status);
    }

    [Fact]
    public void State_serializes()
    {
        var forest = new ForestService(_dir, T0);
        var json = JsonSerializer.Serialize(forest.State(T0, new EnforcementStatus()), Json.Options);
        Assert.Contains("\"fase\": \"idle\"", json);
        Assert.Contains("\"pasesRestantes\": 3", json);
    }
}
