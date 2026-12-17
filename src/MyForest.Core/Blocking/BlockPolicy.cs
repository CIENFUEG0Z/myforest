namespace MyForest.Core.Blocking;

/// Lo que hay que bloquear en este instante.
public sealed record BlockSet(DomainMatcher Domains, DomainMatcher Allowed, IReadOnlySet<string> Processes)
{
    public static readonly BlockSet None = new(DomainMatcher.Empty, DomainMatcher.Empty, new HashSet<string>());
    public bool IsEmpty => Domains.Count == 0 && Processes.Count == 0;

    /// Un dominio permitido explícitamente gana sobre uno bloqueado que lo contenga.
    public bool IsBlockedHost(string host) => Domains.IsBlocked(host) && !Allowed.IsBlocked(host);

    /// Clave estable para saber si cambió algo y hay que reescribir `hosts`.
    public string Key => string.Join(",", Domains.Domains.Order()) + "|" + string.Join(",", Processes.Order());
}

public static class BlockPolicy
{
    /// Nombre de proceso como lo da `Process.ProcessName`: sin `.exe` y en minúsculas.
    public static string ProcessKey(string exe)
    {
        var p = exe.Trim().ToLowerInvariant();
        return p.EndsWith(".exe") ? p[..^4] : p;
    }

    public static BlockSet Compute(BlockConfig config, bool focusActive, IReadOnlySet<string> passCategories)
    {
        if (!focusActive) return BlockSet.None;
        var blocked = config.Categorias.Where(c =>
            c.Nivel == Level.Blocked || (c.Nivel == Level.Friction && !passCategories.Contains(c.Id))).ToList();
        var allowed = new DomainMatcher(config.Categorias.Where(c => c.Nivel == Level.Allowed).SelectMany(c => c.Dominios));
        var domains = blocked.SelectMany(c => c.Dominios).Where(d => !allowed.IsBlocked(d));
        var processes = blocked.SelectMany(c => c.Procesos).Select(ProcessKey).ToHashSet();
        return new BlockSet(new DomainMatcher(domains), allowed, processes);
    }
}
