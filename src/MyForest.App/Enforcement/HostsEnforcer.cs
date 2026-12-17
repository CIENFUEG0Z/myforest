using System.Runtime.InteropServices;
using MyForest.Core;
using MyForest.Core.Blocking;

namespace MyForest.App.Enforcement;

/// Mantiene la sección de MyForest en el archivo `hosts` de Windows igual al bloqueo vigente y
/// vacía la caché DNS del sistema cuando cambia. Requiere privilegios de administrador.
public sealed class HostsEnforcer(EnforcementStatus status)
{
    static readonly string HostsPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    string? _appliedKey;

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    static extern uint DnsFlushResolverCache();

    public void Apply(BlockSet set)
    {
        var key = set.Key;
        if (key == _appliedKey) return;
        if (Write(set.Domains.Domains)) _appliedKey = key;
    }

    /// Quita la sección (al salir, y al arrancar por si la app se cerró de golpe).
    public void Clear()
    {
        if (Write([])) _appliedKey = BlockSet.None.Key;
    }

    bool Write(IEnumerable<string> domains)
    {
        try
        {
            var current = File.Exists(HostsPath) ? File.ReadAllText(HostsPath) : "";
            var next = HostsFile.Render(current, domains);
            if (next != current)
            {
                File.WriteAllText(HostsPath, next);
                DnsFlushResolverCache();
            }
            status.HostsOk = true;
            status.HostsError = null;
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            Fail("Sin permisos de administrador: los sitios no se bloquean en el PC. Abre MyForest desde el acceso directo que crea el instalador.");
        }
        catch (IOException ex)
        {
            // Otro programa (a veces el antivirus) tiene el archivo abierto: se reintenta en el próximo tick.
            Fail($"No se pudo escribir hosts: {ex.Message}");
        }
        return false;
    }

    void Fail(string message)
    {
        if (status.HostsError != message) Log.Write(message);
        status.HostsOk = false;
        status.HostsError = message;
    }
}
