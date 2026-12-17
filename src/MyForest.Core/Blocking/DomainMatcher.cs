namespace MyForest.Core.Blocking;

/// Decide si un nombre de host cae bajo alguno de los dominios bloqueados: coincide el dominio
/// exacto y cualquiera de sus subdominios, nunca un dominio que sólo comparte el sufijo de texto
/// (`x.com` bloquea `api.x.com` pero no `dropbox.com`).
public sealed class DomainMatcher
{
    readonly HashSet<string> _domains;

    public DomainMatcher(IEnumerable<string> domains) =>
        _domains = domains.Select(Normalize).Where(d => d.Length > 0).ToHashSet();

    public static readonly DomainMatcher Empty = new([]);

    public int Count => _domains.Count;
    public IReadOnlyCollection<string> Domains => _domains;

    public static string Normalize(string host)
    {
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (h.StartsWith("*.")) h = h[2..];
        if (h.Contains("://")) h = new Uri(h).Host;
        return h;
    }

    public bool IsBlocked(string host)
    {
        if (_domains.Count == 0) return false;
        var h = Normalize(host);
        while (h.Length > 0)
        {
            if (_domains.Contains(h)) return true;
            var dot = h.IndexOf('.');
            if (dot < 0) return false;
            h = h[(dot + 1)..];
        }
        return false;
    }
}
