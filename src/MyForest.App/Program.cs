using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.AspNetCore.Builder;
using MyForest.App.Enforcement;
using MyForest.Core;

namespace MyForest.App;

public static class Program
{
    const string InstanceName = "MyForest.Windows.Instancia";
    const string TaskName = "MyForest";

    /// Lo dispara `POST /api/ventana/mostrar` (lo usa una segunda instancia para traer la ventana).
    public static event Action? ShowRequested;
    public static void RequestShow() => ShowRequested?.Invoke();

    [STAThread]
    public static void Main(string[] args)
    {
        var dataDir = Storage.DefaultDirectory();

        // Abierta a mano sin elevar (menú Inicio): si ya corre, se le pide que muestre la ventana;
        // si no, se lanza elevada a través de la tarea que registró el instalador (sin UAC), que
        // es lo que permite escribir hosts y abrir el DNS. Sin tarea, sigue sin elevar.
        if (!IsElevated() && !args.Contains("--sin-elevar"))
        {
            if (AskRunningInstanceToShow(dataDir)) return;
            if (RunScheduledTask())
            {
                for (var i = 0; i < 20 && !AskRunningInstanceToShow(dataDir); i++) Thread.Sleep(500);
                return;
            }
        }

        // Una sola instancia. Una no elevada no puede abrir el mutex de una elevada (acceso
        // denegado): también cuenta como "ya corre".
        Mutex? mutex = null;
        bool first;
        try { mutex = new Mutex(true, InstanceName, out first); }
        catch (UnauthorizedAccessException) { first = false; }
        if (!first)
        {
            AskRunningInstanceToShow(dataDir);
            return;
        }

        ApplicationConfiguration.Initialize();
        Log.Init(dataDir);
        Log.Write("Inicio");

        var config = AppConfig.Load(dataDir);
        var status = new EnforcementStatus();
        var forest = new ForestService(dataDir, DateTime.UtcNow);
        var hosts = new HostsEnforcer(status);
        hosts.Clear(); // por si la app se cerró de golpe con la sección puesta

        var web = WebServer.Build(forest, config, status, RequestShow);
        try
        {
            web.StartAsync().GetAwaiter().GetResult();
        }
        catch (IOException ex)
        {
            MessageBox.Show($"No se pudo abrir el puerto {config.Puerto}: {ex.Message}", "MyForest",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var cts = new CancellationTokenSource();
        var dns = new DnsFilterServer(config.PuertoDns, () => forest.CurrentBlockSet(DateTime.UtcNow),
            () => forest.GetRules().DnsUpstream, status);
        dns.Start(cts.Token);

        var context = new TrayContext(forest, hosts, status, config, dataDir, args.Contains("--oculto"));
        Application.Run(context);

        cts.Cancel();
        dns.Stop();
        hosts.Clear();
        web.StopAsync().GetAwaiter().GetResult();
        Log.Write("Salida");
        mutex?.ReleaseMutex();
    }

    static bool IsElevated() => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    static bool RunScheduledTask()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/run /tn \"{TaskName}\"")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            if (p is null) return false;
            p.WaitForExit(10_000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    static bool AskRunningInstanceToShow(string dataDir)
    {
        try
        {
            var config = AppConfig.Load(dataDir);
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{config.Puerto}/api/ventana/mostrar");
            req.Headers.Add("X-MyForest-Token", config.Token);
            return http.Send(req).IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// Ícono en la bandeja con el reloj, el bucle de bloqueo (una vez por segundo) y la ventana.
sealed class TrayContext : ApplicationContext
{
    readonly ForestService _forest;
    readonly HostsEnforcer _hosts;
    readonly EnforcementStatus _status;
    readonly NotifyIcon _tray;
    readonly MainForm _form;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    public TrayContext(ForestService forest, HostsEnforcer hosts, EnforcementStatus status, AppConfig config,
        string dataDir, bool startHidden)
    {
        _forest = forest;
        _hosts = hosts;
        _status = status;
        var icon = TreeIcon();
        _form = new MainForm($"http://127.0.0.1:{config.Puerto}/?t={config.Token}", dataDir, icon);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir MyForest", null, (_, _) => _form.ShowAndFocus());
        menu.Items.Add("Abrir en el navegador", null, (_, _) => App.MainForm.OpenInBrowser($"http://127.0.0.1:{config.Puerto}/?t={config.Token}"));
        menu.Items.Add("Carpeta de datos", null, (_, _) => App.MainForm.OpenInBrowser(dataDir));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => Quit());

        _tray = new NotifyIcon { Icon = icon, Text = "MyForest", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => _form.ShowAndFocus();

        Program.ShowRequested += OnShowRequested;

        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        OnTick();
        if (startHidden) _ = _form.Handle; // crea la ventana sin mostrarla
        else _form.Show();
    }

    void OnShowRequested()
    {
        if (_form.IsHandleCreated) _form.BeginInvoke(_form.ShowAndFocus);
    }

    void OnTick()
    {
        var now = DateTime.UtcNow;
        try
        {
            var ended = _forest.Tick(now);
            var set = _forest.CurrentBlockSet(now);
            ProcessGuard.Enforce(set, _status);
            _hosts.Apply(set);

            var label = _forest.TrayLabel();
            _tray.Text = label.Length == 0 ? "MyForest" : $"MyForest · {label}";
            if (ended is not null)
                _tray.ShowBalloonTip(5000, "MyForest",
                    ended.Status == SessionStatus.Completed ? "¡Árbol plantado! El bloqueo terminó." : "El árbol se marchitó.",
                    ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log.Write($"Error en el bucle: {ex}");
        }
    }

    void Quit()
    {
        if (_forest.IsFocusing)
        {
            var answer = MessageBox.Show(
                "Hay una sesión de foco en curso. Si sales, el árbol se marchita y el bloqueo termina.\n\n¿Salir igual?",
                "MyForest", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
            _forest.GiveUp(DateTime.UtcNow);
        }
        _timer.Stop();
        Program.ShowRequested -= OnShowRequested;
        _tray.Visible = false;
        _form.AllowClose = true;
        _form.Close();
        ExitThread();
    }

    /// Ícono dibujado en código (un abeto sobre un círculo) para no depender de un .ico.
    static Icon TreeIcon()
    {
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(0xE8, 0xF5, 0xE9));
            g.FillEllipse(bg, 2, 2, 60, 60);
            using var trunk = new SolidBrush(Color.FromArgb(0x6D, 0x4C, 0x41));
            g.FillRectangle(trunk, 28, 44, 8, 12);
            using var leaves = new SolidBrush(Color.FromArgb(0x2E, 0x8B, 0x57));
            g.FillPolygon(leaves, new PointF[] { new(32, 8), new(50, 34), new(14, 34) });
            g.FillPolygon(leaves, new PointF[] { new(32, 18), new(54, 48), new(10, 48) });
        }
        var handle = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(handle).Clone();
        DestroyIcon(handle);
        return icon;
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);
}
