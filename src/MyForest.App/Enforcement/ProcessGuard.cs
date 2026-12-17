using System.Diagnostics;
using MyForest.Core;
using MyForest.Core.Blocking;

namespace MyForest.App.Enforcement;

/// Cierra los programas bloqueados mientras dura la sesión. Se llama una vez por segundo: un
/// programa alcanza a abrirse, pero se cierra enseguida.
public static class ProcessGuard
{
    public static void Enforce(BlockSet set, EnforcementStatus status)
    {
        if (set.Processes.Count == 0) return;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (!set.Processes.Contains(p.ProcessName.ToLowerInvariant())) continue;
                p.Kill(entireProcessTree: true);
                Interlocked.Increment(ref status.ProcessesClosed);
                Log.Write($"Cerrado {p.ProcessName} (pid {p.Id})");
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // Terminó solo o pertenece a otro usuario/servicio: no hay nada que hacer.
            }
            finally
            {
                p.Dispose();
            }
        }
    }
}
