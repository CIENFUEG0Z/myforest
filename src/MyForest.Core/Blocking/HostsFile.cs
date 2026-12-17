using System.Text;

namespace MyForest.Core.Blocking;

/// Sección administrada del archivo `hosts` de Windows. MyForest sólo escribe entre sus dos
/// marcadores y nunca toca el resto del archivo; al cerrar (o al arrancar, por si se cayó) la
/// sección se quita.
///
/// `hosts` no admite comodines, así que cada dominio se expande a los subdominios con que suele
/// entrarse desde un navegador (`www.`, `m.`, ...). Basta con bloquear el host de la página: sin
/// él el sitio no carga aunque sus CDN sigan resolviendo. El celular usa el filtro DNS, que sí
/// cubre todos los subdominios.
public static class HostsFile
{
    public const string Begin = "# >>> MyForest: bloqueo de sesión de foco (no editar a mano) >>>";
    public const string End = "# <<< MyForest <<<";

    static readonly string[] Prefixes = ["", "www.", "m.", "mobile.", "web.", "app.", "i.", "api."];

    public static IEnumerable<string> Expand(IEnumerable<string> domains) =>
        domains.SelectMany(d => Prefixes.Select(p => p + d)).Distinct().Order();

    /// Devuelve `text` sin la sección de MyForest (si la había).
    public static string Strip(string text)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var start = lines.IndexOf(Begin);
        if (start < 0) return text;
        var end = lines.IndexOf(End, start);
        var count = (end < 0 ? lines.Count : end + 1) - start;
        lines.RemoveRange(start, count);
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return string.Join(nl, lines) + nl;
    }

    /// Devuelve `text` con la sección de MyForest bloqueando `domains`; sin dominios, la quita.
    public static string Render(string text, IEnumerable<string> domains)
    {
        var baseText = Strip(text);
        var hosts = Expand(domains).ToList();
        if (hosts.Count == 0) return baseText;
        var nl = baseText.Contains("\r\n") || baseText.Length == 0 ? "\r\n" : "\n";
        var sb = new StringBuilder(baseText.TrimEnd('\r', '\n'));
        if (sb.Length > 0) sb.Append(nl).Append(nl);
        sb.Append(Begin).Append(nl);
        foreach (var h in hosts)
        {
            sb.Append("0.0.0.0 ").Append(h).Append(nl);
            sb.Append(":: ").Append(h).Append(nl);
        }
        sb.Append(End).Append(nl);
        return sb.ToString();
    }
}
