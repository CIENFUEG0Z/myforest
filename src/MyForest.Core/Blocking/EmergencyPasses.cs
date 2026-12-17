namespace MyForest.Core.Blocking;

public static class PassState
{
    public const string Waiting = "esperando", Ready = "listo", Active = "activo", Expired = "vencido";
}

public sealed class EmergencyPass
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CategoriaId { get; set; } = "";
    public string Motivo { get; set; } = "";
    public DateTime PedidoEn { get; set; }
    public DateTime DisponibleEn { get; set; }
    public DateTime? VenceEn { get; set; }
    /// Un pase `listo` que no se confirma en este plazo vence solo.
    public DateTime CaducaSinConfirmar { get; set; }

    public string State(DateTime now)
    {
        if (VenceEn is { } v) return now < v ? PassState.Active : PassState.Expired;
        if (now < DisponibleEn) return PassState.Waiting;
        return now < CaducaSinConfirmar ? PassState.Ready : PassState.Expired;
    }
}

/// Pases de emergencia de la sesión en curso. La fricción es: motivo escrito con un mínimo de
/// caracteres, espera de `EsperaSeg`, confirmación explícita al terminar la espera ("¿todavía lo
/// necesitas?"), duración limitada y un máximo de pases por sesión. Sólo las categorías
/// `friccion` admiten pase.
public sealed class EmergencyPasses
{
    public static readonly TimeSpan ConfirmWindow = TimeSpan.FromMinutes(2);

    public List<EmergencyPass> Passes { get; set; } = [];

    public void Reset() => Passes.Clear();

    public int Remaining(BlockConfig config) => Math.Max(0, config.PasesPorSesion - Passes.Count);

    public (EmergencyPass? pass, string? error) Request(BlockConfig config, string categoryId, string motivo, DateTime now)
    {
        var category = config.Categorias.FirstOrDefault(c => c.Id == categoryId);
        if (category is null) return (null, "Esa categoría no existe.");
        if (category.Nivel == Level.Blocked)
            return (null, $"«{category.Nombre}» no admite pases: la única salida es rendirse.");
        if (category.Nivel == Level.Allowed) return (null, $"«{category.Nombre}» ya está permitida.");
        motivo = motivo.Trim();
        if (motivo.Length < config.MotivoMinimo)
            return (null, $"Escribe el motivo con al menos {config.MotivoMinimo} caracteres.");
        if (Passes.Any(p => p.CategoriaId == categoryId && p.State(now) is PassState.Waiting or PassState.Ready or PassState.Active))
            return (null, "Ya hay un pase en curso para esa categoría.");
        if (Remaining(config) == 0) return (null, "No quedan pases de emergencia en esta sesión.");

        var available = now.AddSeconds(config.EsperaSeg);
        var pass = new EmergencyPass
        {
            CategoriaId = categoryId, Motivo = motivo, PedidoEn = now, DisponibleEn = available,
            CaducaSinConfirmar = available + ConfirmWindow,
        };
        Passes.Add(pass);
        return (pass, null);
    }

    public string? Confirm(BlockConfig config, Guid id, DateTime now)
    {
        var pass = Passes.FirstOrDefault(p => p.Id == id);
        if (pass is null) return "Ese pase no existe.";
        switch (pass.State(now))
        {
            case PassState.Waiting: return "Todavía no termina la espera.";
            case PassState.Active: return null;
            case PassState.Expired: return "Ese pase ya venció; pide otro.";
        }
        pass.VenceEn = now.AddMinutes(config.DuracionPaseMin);
        return null;
    }

    public HashSet<string> ActiveCategories(DateTime now) =>
        Passes.Where(p => p.State(now) == PassState.Active).Select(p => p.CategoriaId).ToHashSet();
}
