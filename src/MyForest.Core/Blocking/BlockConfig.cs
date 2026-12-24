namespace MyForest.Core.Blocking;

public static class Level
{
    /// Sin pase de emergencia: la única salida es rendirse y marchitar el árbol.
    public const string Blocked = "bloqueado";
    /// Se abre con un pase de emergencia: motivo escrito, espera, confirmación y tiempo limitado.
    public const string Friction = "friccion";
    public const string Allowed = "permitido";
    public static readonly string[] All = [Blocked, Friction, Allowed];
}

public sealed class Category
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Nivel { get; set; } = Level.Blocked;
    /// Dominios bloqueados junto con todos sus subdominios (`instagram.com` cubre `i.instagram.com`).
    public List<string> Dominios { get; set; } = [];
    /// Ejecutables de Windows que se cierran (`steam.exe`).
    public List<string> Procesos { get; set; } = [];
}

/// Reglas de bloqueo, guardadas en `bloqueo.json`. Los valores por defecto sólo se usan
/// mientras ese archivo no exista.
public sealed class BlockConfig
{
    public List<Category> Categorias { get; set; } = DefaultCategories();
    public int EsperaSeg { get; set; } = 60;
    public int DuracionPaseMin { get; set; } = 10;
    public int PasesPorSesion { get; set; } = 3;
    public int MotivoMinimo { get; set; } = 20;
    /// En Pomodoro, si el descanso dentro de la sesión también bloquea.
    public bool BloquearEnDescansoPomodoro { get; set; } = true;
    /// DNS reales a los que el filtro del celular reenvía lo que no bloquea.
    public List<string> DnsUpstream { get; set; } = ["1.1.1.1", "8.8.8.8"];

    public static List<Category> DefaultCategories() =>
    [
        new()
        {
            Id = "redes", Nombre = "Redes sociales", Nivel = Level.Blocked,
            // Asura Scans cambia de dirección seguido: van la vigente y las anteriores.
            Dominios = ["instagram.com", "facebook.com", "asurascans.com", "cdninstagram.com", "fb.com",
                        "fb.watch", "asuracomic.net", "asuratoon.com", "asura.gg"],
        },
        new()
        {
            Id = "streaming", Nombre = "Series y streaming", Nivel = Level.Blocked,
            Dominios = ["netflix.com", "disneyplus.com", "primevideo.com", "hbomax.com", "crunchyroll.com",
                        "movistartv.cl", "movistarplay.cl", "max.com", "nflxvideo.net", "nflximg.net",
                        "disney-plus.net", "dssott.com", "bamgrid.com"],
        },
        new()
        {
            Id = "video", Nombre = "YouTube", Nivel = Level.Friction,
            Dominios = ["youtube.com", "youtu.be", "youtube-nocookie.com", "googlevideo.com", "ytimg.com",
                        "youtubei.googleapis.com"],
        },
        new()
        {
            Id = "mensajeria", Nombre = "WhatsApp y Telegram", Nivel = Level.Allowed,
            Dominios = ["whatsapp.com", "whatsapp.net", "telegram.org", "t.me"],
            Procesos = ["WhatsApp.exe", "Telegram.exe"],
        },
        new() { Id = "juegos", Nombre = "Juegos", Nivel = Level.Blocked },
        new() { Id = "random", Nombre = "Sitios random", Nivel = Level.Blocked },
    ];

    /// Normaliza lo que llega del usuario y devuelve el primer error, o `null`.
    public string? Validate()
    {
        if (EsperaSeg is < 0 or > 3600) return "La espera debe estar entre 0 y 3600 s.";
        if (DuracionPaseMin is < 1 or > 120) return "La duración del pase debe estar entre 1 y 120 min.";
        if (PasesPorSesion is < 0 or > 20) return "Los pases por sesión deben estar entre 0 y 20.";
        if (MotivoMinimo is < 0 or > 500) return "El motivo mínimo debe estar entre 0 y 500 caracteres.";
        var ids = new HashSet<string>();
        foreach (var c in Categorias)
        {
            c.Id = c.Id.Trim().ToLowerInvariant();
            c.Nombre = c.Nombre.Trim();
            if (c.Id.Length == 0 || !ids.Add(c.Id)) return $"Id de categoría vacío o repetido: «{c.Id}».";
            if (!Level.All.Contains(c.Nivel)) return $"Nivel desconocido en «{c.Nombre}»: {c.Nivel}.";
            c.Dominios = c.Dominios.Select(DomainMatcher.Normalize).Where(d => d.Length > 0).Distinct().ToList();
            c.Procesos = c.Procesos.Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        return null;
    }
}
