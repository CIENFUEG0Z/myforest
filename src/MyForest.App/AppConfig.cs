using System.Security.Cryptography;
using MyForest.Core;

namespace MyForest.App;

/// Configuración local de la app (`config.json`): el token que empareja el celular y el puerto.
public sealed class AppConfig
{
    public string Token { get; set; } = "";
    public int Puerto { get; set; } = 8765;
    /// Puerto del filtro DNS para el celular. Android sólo acepta DNS en el 53.
    public int PuertoDns { get; set; } = 53;

    public static AppConfig Load(string dir)
    {
        var path = Path.Combine(dir, "config.json");
        var config = Storage.Load(path, () => new AppConfig());
        if (string.IsNullOrWhiteSpace(config.Token))
        {
            config.Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            Storage.Save(path, config);
        }
        return config;
    }
}

public static class Log
{
    static readonly object Gate = new();
    static string? _path;

    public static void Init(string dir) => _path = Path.Combine(dir, "registro.log");

    public static void Write(string message)
    {
        if (_path is null) return;
        lock (Gate)
        {
            try
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > 1_000_000) File.Delete(_path);
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch (IOException) { }
        }
    }
}
