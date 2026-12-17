using System.Text.Json;

namespace MyForest.Core;

/// Lectura y escritura atómica de archivos JSON en la carpeta de datos
/// (`%APPDATA%\MyForest` en Windows).
public static class Storage
{
    public static string DefaultDirectory()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyForest");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// Lee `path`; si no existe devuelve `fallback()`. Si está corrupto lo aparta como
    /// `<nombre>.corrupto-<fecha>.json` en vez de pisarlo, y devuelve `fallback()`.
    public static T Load<T>(string path, Func<T> fallback)
    {
        if (!File.Exists(path)) return fallback();
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json.Options) ?? fallback();
        }
        catch (JsonException)
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(path, Path.ChangeExtension(path, $".corrupto-{stamp}.json"), overwrite: true);
            return fallback();
        }
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json.Options));
        File.Move(tmp, path, overwrite: true);
    }

    public static void Delete(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
