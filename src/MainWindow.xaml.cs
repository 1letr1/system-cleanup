using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SystemCleanup;

public sealed record DriveView(string Name, string Size, string Free, IReadOnlyList<Row> Rows);

public partial class MainWindow : Window
{
    private List<Row> _rows = [];
    private CleanResult? _cleaned;
    private string? _drive; // null: all drives

    private readonly bool _otherUser;

    public MainWindow(bool otherUser)
    {
        _otherUser = otherUser;
        InitializeComponent();
        BuildDriveFilter();
        AutostartBox.Visibility = AutoCleanBox.Visibility = otherUser ? Visibility.Collapsed : Visibility.Visible;
        AutostartBox.IsChecked = Autostart.Enabled;
        AutoCleanBox.IsChecked = Settings.AutoClean;
        AutoCleanBox.IsEnabled = Autostart.Enabled;
        // Checked and Unchecked, not Click: screen readers toggle the box without a Click event.
        AutostartBox.Checked += AutostartChanged;
        AutostartBox.Unchecked += AutostartChanged;
        AutoCleanBox.Checked += AutoCleanChanged;
        AutoCleanBox.Unchecked += AutoCleanChanged;
        AdminButton.Visibility = Environment.IsPrivilegedProcess ? Visibility.Collapsed : Visibility.Visible;
        SourceInitialized += (_, _) => Shell.UseDarkTitleBar(new WindowInteropHelper(this).Handle, 0x151414);
        Loaded += async (_, _) => await ScanAll(null);
    }

    private async Task ScanAll(CleanResult? cleaned)
    {
        SetBusy(Text.Get(cleaned is null ? "scanning" : "rechecking"), Text.Get("scanning.note"));
        var admin = Environment.IsPrivilegedProcess;
        var found = await Task.Run(() => Catalog.Build()
            .Where(c => Catalog.IsShown(c, admin, _otherUser))
            .AsParallel()
            .SelectMany(c =>
            {
                var blocked = Cleaner.IsBlocked(c);
                return Cleaner.ByDrive(c, Cleaner.Scan(c)).Select(d => new Row(c, d.Drive, d.Scan, blocked));
            })
            .Where(r => r.Scan.Size > 0)
            .OrderByDescending(r => r.Scan.Size)
            .ToList());

        _rows = found;
        _cleaned = cleaned;
        foreach (var row in _rows)
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Row.Selected)) Refresh(); };
        SetEnabled(true);
        ShowDrive(_drive);
    }

    private void BuildDriveFilter()
    {
        string?[] choices = [null, .. Catalog.Drives().Select(d => Cleaner.DriveOf(d.Name))];
        foreach (var drive in choices)
        {
            var button = new RadioButton
            {
                Content = drive ?? Text.Get("drives.all"),
                IsChecked = drive is null,
            };
            button.Checked += (_, _) => ShowDrive(drive);
            DriveFilter.Children.Add(button);
        }
    }

    private void ShowDrive(string? drive)
    {
        _drive = drive;
        Rows.ItemsSource = Visible().ToList();
        Refresh();
    }

    private IEnumerable<Row> Visible() => _rows.Where(r => _drive is null || r.Drive == _drive);

    private void Refresh()
    {
        var total = Visible().Sum(r => r.Scan.Size);
        var selected = Visible().Where(r => r.Selected).Sum(r => r.Scan.Size);
        Headline.Text = total == 0 ? Text.Get("empty") : Text.Get("total", Format.Size(total));
        Subline.Text = _cleaned is not null ? Describe(_cleaned) : Text.Get(total == 0 ? "empty.note" : "total.note");
        CleanButton.Content = selected == 0 ? Text.Get("clean") : Text.Get("clean.size", Format.Size(selected));
        CleanButton.IsEnabled = selected > 0;
        Charts.ItemsSource = Visible().GroupBy(r => r.Drive).OrderBy(g => g.Key).Select(ViewOf).ToList();
    }

    private static DriveView ViewOf(IGrouping<string, Row> rows)
    {
        return new(rows.Key, Format.Size(rows.Sum(r => r.Scan.Size)), FreeSpace(rows.Key),
            rows.OrderBy(r => r.ColorOrder).ToList());
    }

    /// <summary>Empty if the drive was unplugged after the scan or is not a drive letter.</summary>
    public static string FreeSpace(string name)
    {
        try
        {
            var drive = new DriveInfo(name);
            return Text.Get("drive.free", Format.Size(drive.AvailableFreeSpace), Format.Size(drive.TotalSize));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    }

    private static string Describe(CleanResult result)
    {
        var parts = new List<string> { Text.Get("freed", Format.Size(result.Freed)) };
        if (result.Recycled > 0) parts.Add(Text.Get("recycled", Format.Size(result.Recycled)));
        if (result.Skipped > 0) parts.Add(Text.Get("skipped", result.Skipped));
        return string.Join(" · ", parts);
    }

    private void SetBusy(string headline, string subline)
    {
        Headline.Text = headline;
        Subline.Text = subline;
        SetEnabled(false);
        CleanButton.Content = Text.Get("clean");
    }

    private void SetEnabled(bool enabled) =>
        Rows.IsEnabled = Charts.IsEnabled = DriveFilter.IsEnabled =
            RescanButton.IsEnabled = CleanButton.IsEnabled = AdminButton.IsEnabled = enabled;

    private async void Rescan(object sender, RoutedEventArgs e) => await ScanAll(null);

    private async void Clean(object sender, RoutedEventArgs e)
    {
        // Bins go first, otherwise installers moved there would be erased in the same run.
        // Their size is read again: files may have been deleted since the scan.
        var chosen = Visible().Where(r => r.Selected).OrderBy(r => r.Category.Mode != Mode.RecycleBin)
            .Select(r => (r.Category, Scan: r.Category.Mode == Mode.RecycleBin
                ? r.Scan with { Size = Shell.RecycleBinSize(r.Category.Roots[0]) }
                : r.Scan)).ToList();
        var binSize = chosen.Where(c => c.Category.Mode == Mode.RecycleBin).Sum(c => c.Scan.Size);
        if (binSize > 0 && MessageBox.Show(this,
                Text.Get("confirm.text", Format.Size(binSize)), Text.Get("confirm.title"),
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;

        SetBusy(Text.Get("cleaning"), Text.Get("cleaning.note"));
        var result = await Task.Run(() => chosen.Aggregate(
            CleanResult.Empty, (sum, c) => sum.Add(Cleaner.Clean(c.Category, c.Scan))));
        await ScanAll(result);
    }

    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        var row = (Row)((FrameworkElement)sender).DataContext;
        var category = row.Category;
        var target = category.Mode == Mode.RecycleBin
            ? "shell:RecycleBinFolder"
            : category.Roots.FirstOrDefault(r => Directory.Exists(r) && Cleaner.DriveOf(r) == row.Drive);
        if (target is not null) Process.Start("explorer.exe", [target]);
    }

    private void AutostartChanged(object sender, RoutedEventArgs e)
    {
        Autostart.Enabled = AutostartBox.IsChecked == true;
        AutoCleanBox.IsEnabled = Autostart.Enabled;
    }

    private void AutoCleanChanged(object sender, RoutedEventArgs e) => Settings.AutoClean = AutoCleanBox.IsChecked == true;

    private void RestartAsAdmin(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--restart --lang={Text.Language} --user={App.UserId}") { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (Win32Exception) { } // the user declined the UAC prompt
    }
}
