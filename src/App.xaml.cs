using System.Security.Principal;
using System.Windows;
using Forms = System.Windows.Forms;

namespace SystemCleanup;

public partial class App : Application
{
    private const long WorthMentioning = 500L * 1024 * 1024;

    private EventWaitHandle? _showSignal;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _window;
    private bool _otherUser;

    public static string UserId
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User!.Value;
        }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.FirstOrDefault(a => a.StartsWith("--lang=")) is { } language) Text.Use(language["--lang=".Length..]);
        _otherUser = e.Args.FirstOrDefault(a => a.StartsWith("--user=")) is { } user && user["--user=".Length..] != UserId;
        var background = e.Args.Contains("--background");
        if (!BecomeOnlyInstance(isRestart: e.Args.Contains("--restart"), quiet: background))
        {
            Shutdown();
            return;
        }

        Autostart.RefreshPath();
        if (!background)
        {
            ShowWindow();
            return;
        }

        // Let the system finish starting up first.
        await Task.Delay(TimeSpan.FromSeconds(30));
        if (_window is null) await RunInBackground();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        base.OnExit(e);
    }

    private bool BecomeOnlyInstance(bool isRestart, bool quiet)
    {
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SystemCleanup.Show", out var created);
                if (created) break;
                if (!isRestart || attempt == 50)
                {
                    _showSignal.Set();
                    return false;
                }
                // The previous copy is closing after a restart as administrator.
                _showSignal.Dispose();
                Thread.Sleep(100);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // A copy with administrator rights is running and cannot be asked to show its window.
            if (!quiet) MessageBox.Show(Text.Get("already.open"), Text.Get("app"));
            return false;
        }

        ThreadPool.RegisterWaitForSingleObject(
            _showSignal, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    private async Task RunInBackground()
    {
        var autoClean = Settings.AutoClean;
        var (found, result) = await Task.Run(() =>
        {
            var safe = Catalog.Build().Where(c => c.Safe && !Cleaner.IsBlocked(c))
                .Select(c => (Category: c, Scan: Cleaner.Scan(c))).ToList();
            var total = CleanResult.Empty;
            if (autoClean)
                foreach (var (category, scan) in safe) total = total.Add(Cleaner.Clean(category, scan));
            return (safe.Sum(s => s.Scan.Size), total);
        });
        if (_window is not null) return;

        if (autoClean && result.Freed > 0) Notify(Text.Get("freed", Format.Size(result.Freed)), Text.Get("notify.cleaned.note"));
        else if (!autoClean && found >= WorthMentioning) Notify(Text.Get("notify.found", Format.Size(found)), Text.Get("notify.found.note"));
        else Shutdown();
    }

    private void Notify(string title, string text)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(Text.Get("open"), null, (_, _) => ShowWindow());
        menu.Items.Add(Text.Get("exit"), null, (_, _) => Shutdown());
        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = SystemCleanup.Text.Get("app"),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, args) => { if (args.Button == Forms.MouseButtons.Left) ShowWindow(); };
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
        _tray.ShowBalloonTip(10_000, title, text, Forms.ToolTipIcon.None);
    }

    private void ShowWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(_otherUser);
            _window.Closed += (_, _) => Shutdown();
            _window.Show();
        }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }
}
