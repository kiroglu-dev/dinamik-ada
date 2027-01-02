using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DinamikAda.Core;
using DinamikAda.Services;
using DinamikAda.UI;
using Forms = System.Windows.Forms;

namespace DinamikAda;

public partial class App : Application
{
    private const string InstanceName = @"Local\DinamikAda-7c1f";
    private static readonly DateTime StartedAt = DateTime.UtcNow;

    private Mutex? _instance;
    private EventWaitHandle? _signal;
    private RegisteredWaitHandle? _signalWait;
    private IslandController? _controller;
    private SettingsWindow? _settingsWindow;
    private SetupWindow? _setupWindow;
    private Forms.NotifyIcon? _tray;
    private bool _ending;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--mcp", ..])
        {
            // Claude ve ChatGPT bu kipi başlatır: pencere ve tek kopya denetimi yok, yalnızca açık adaya köprü.
            try { AgentBridge.RunStdio(Console.OpenStandardInput(), Console.OpenStandardOutput()); }
            catch (IOException) { /* İstemci kapandı. */ }
            Environment.Exit(0);
        }

        if (e.Args is ["--guard", var pid, var root])
        {
            // Uygulama çökerse görev çubuğunu geri getiren koruma süreci.
            TaskbarService.Guard(int.Parse(pid), root);
            Environment.Exit(0);
        }

        if (e.Args is ["--restore-taskbar"])
        {
            TaskbarService.Restore(AppPaths.Root, null);
            Environment.Exit(0);
        }

        DispatcherUnhandledException += OnUiException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Crash(a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) =>
        {
            Log.Error("Gözden kaçan görev hatası", a.Exception);
            a.SetObserved();
        };

        if (DevTools.TryRun(this, e.Args)) return;

        if (!Claim(e.Args.Contains("--restarted")))
        {
            Shutdown();
            return;
        }

        var store = new SettingsStore(AppPaths.Settings);
        store.Load();
        Loc.Apply(store.Current.Language);
        Log.Info($"Başladı, sürüm {typeof(App).Assembly.GetName().Version}, Windows {Environment.OSVersion.Version}");

        _controller = new IslandController(store);
        _controller.OpenSettingsRequested += ShowSettings;
        _controller.OpenSetupRequested += ShowSetup;
        _controller.Start();
        Safe.Run("Bildirim alanı simgesi", CreateTray);

        // Yerel (WPF/sürücü) çökmelerinde Windows uygulamayı yeniden açar: 8 = yeniden başlatmada açma.
        _ = Native.RegisterApplicationRestart("--restarted", 8);

        if (!store.Current.FirstRunDone) ShowSetup();
    }

    private void ShowSetup()
    {
        if (_controller is null) return;
        if (_setupWindow is null)
        {
            _setupWindow = new SetupWindow(_controller);
            _setupWindow.Closed += (_, _) => _setupWindow = null;
            _setupWindow.Show();
            // Kapatılsa da bir daha kendiliğinden açılmaz, ayarlardan açılabilir.
            if (!_controller.Settings.FirstRunDone) _controller.Store.Update(s => s.FirstRunDone = true);
        }

        _setupWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        End();
        base.OnExit(e);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        End();
        base.OnSessionEnding(e);
    }

    private void End()
    {
        if (_ending) return;
        _ending = true;
        _signalWait?.Unregister(null);
        if (_tray is { } tray)
        {
            tray.Visible = false;
            tray.Dispose();
        }

        if (_controller is { } controller) Safe.Run("Kapanış", controller.Dispose);
        _instance?.Dispose();
        _signal?.Dispose();
    }

    /// <summary>Uygulama zaten açıksa ikinci kopya ona ayarlarını açtırıp kapanır.</summary>
    private bool Claim(bool restarted)
    {
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + "-settings");
        for (var attempt = 0; ; attempt++)
        {
            _instance = new Mutex(false, InstanceName, out var created);
            if (created) break;
            _instance.Dispose();
            _instance = null;
            if (!restarted || attempt >= 25)
            {
                if (!restarted) _signal.Set();
                return false;
            }

            Thread.Sleep(200); // Çöken önceki kopyanın kapanmasını bekle.
        }

        _signalWait = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => Ui.Post(() => ShowSettings()), null, -1, false);
        return true;
    }

    private void ShowSettings(int section = -1)
    {
        if (_controller is null) return;
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_controller, Math.Max(0, section));
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        else if (section >= 0) _settingsWindow.Go(section);

        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, a) =>
        {
            menu.Items.Clear();
            menu.Items.Add(Loc.T("Ayarlar", "Settings"), null, (_, _) => ShowSettings());
            var startup = new Forms.ToolStripMenuItem(Loc.T("Windows ile başlat", "Start with Windows")) { Checked = StartupManager.IsEnabled };
            startup.Click += (_, _) => Safe.Run("Otomatik başlatma", () => StartupManager.Set(!StartupManager.IsEnabled));
            menu.Items.Add(startup);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(Loc.T("Çıkış", "Quit"), null, (_, _) => Shutdown());
            a.Cancel = false;
        };
        using var stream = GetResourceStream(new Uri("/DinamikAda;component/Assets/icon.ico", UriKind.Relative)).Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Dinamik Ada",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, a) =>
        {
            if (a.Button == Forms.MouseButtons.Left) ShowSettings();
        };
    }

    private int _uiErrors;
    private DateTime _uiErrorWindow;

    private void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Arayüz hatası", e.Exception);
        e.Handled = true;
        // Tek tük hata yutulur; sürekli tekrarlıyorsa temiz bir başlangıç daha güvenlidir.
        if (DateTime.UtcNow - _uiErrorWindow > TimeSpan.FromMinutes(1)) (_uiErrorWindow, _uiErrors) = (DateTime.UtcNow, 0);
        if (++_uiErrors > 20) Crash(null);
    }

    private static void Crash(Exception? exception)
    {
        Log.Error("Beklenmeyen hata, yeniden başlatılıyor", exception);
        // Açılışta çöküyorsa sonsuz döngüye girme.
        if (DateTime.UtcNow - StartedAt > TimeSpan.FromSeconds(30) && Environment.ProcessPath is { } path)
        {
            try { Process.Start(new ProcessStartInfo(path, "--restarted"))?.Dispose(); }
            catch (Exception e) { Log.Error("Yeniden başlatılamadı", e); }
        }

        Environment.Exit(1);
    }
}
