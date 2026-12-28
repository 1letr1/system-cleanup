using System.IO;

namespace SystemCleanup;

public static class Catalog
{
    public static List<Category> Build()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var downloads = Shell.DownloadsFolder();

        var drives = Drives().Select(d => d.Name).ToArray();
        var steam = drives.SelectMany(d => new[] { "Steam", "SteamLibrary" }.Select(f => Path.Combine(d, f)))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"))
            .Select(f => Path.Combine(f, @"steamapps\shadercache"));

        var categories = new List<Category>
        {
            Make("temp", Mode.Entries, [Path.GetTempPath()]) with { Safe = true, MinAge = TimeSpan.FromDays(3) },
        };

        categories.AddRange(drives.Select(d => Make("bin", Mode.RecycleBin, [d])));
        categories.AddRange(Browsers(local));

        categories.Add(Make("dumps", Mode.Entries,
            [
                Path.Combine(local, "CrashDumps"),
                Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"),
                Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"),
            ]) with { Safe = true, MinAge = TimeSpan.FromDays(1) });
        categories.Add(Make("shaders", Mode.Files,
            [
                Path.Combine(local, "D3DSCache"),
                Path.Combine(local, @"NVIDIA\DXCache"),
                Path.Combine(local, @"NVIDIA\GLCache"),
                Path.Combine(local, @"AMD\DxCache"),
                .. steam,
            ]));
        categories.Add(Make("packages", Mode.Files,
            [
                Path.Combine(local, @"pip\Cache"),
                Path.Combine(local, @"npm-cache\_cacache"),
                Path.Combine(local, @"NuGet\v3-cache"),
            ]) with { MinAge = TimeSpan.FromDays(1) });
        // Network folders have no Recycle Bin, so installers there would be erased for good.
        if (downloads is not null && drives.Any(d => downloads.StartsWith(d, StringComparison.OrdinalIgnoreCase)))
        {
            categories.Add(Make("installers", Mode.ToRecycleBin, [downloads])
                with { MinAge = TimeSpan.FromDays(90), Extensions = [".exe", ".msi"] });
        }
        categories.Add(Make("wintemp", Mode.Entries, [Path.Combine(windows, "Temp")]) with { NeedsAdmin = true, MinAge = TimeSpan.FromDays(3) });
        categories.Add(Make("updates", Mode.Entries, [Path.Combine(windows, @"SoftwareDistribution\Download")])
            with { NeedsAdmin = true, MinAge = TimeSpan.FromDays(30) });
        return categories;
    }

    /// <summary>
    /// With someone else's administrator password the program runs as that person,
    /// so only system folders are shown, never their personal files.
    /// </summary>
    public static bool IsShown(Category category, bool elevated, bool otherUser) =>
        category.NeedsAdmin ? elevated : !otherUser;

    public static IEnumerable<DriveInfo> Drives() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady);

    private static Category Make(string id, Mode mode, string[] roots) =>
        new(id, Text.Get(id + ".name"), Text.Get(id + ".note"), mode, roots);

    private static IEnumerable<Category> Browsers(string local)
    {
        (string Id, string Name, string Process, string Data)[] chromium =
        [
            ("chrome", "Chrome", "chrome", @"Google\Chrome\User Data"),
            ("edge", "Edge", "msedge", @"Microsoft\Edge\User Data"),
            ("yandex", "Yandex Browser", "browser", @"Yandex\YandexBrowser\User Data"),
            ("brave", "Brave", "brave", @"BraveSoftware\Brave-Browser\User Data"),
            ("opera", "Opera", "opera", @"Opera Software\Opera Stable"),
            ("operagx", "Opera GX", "opera", @"Opera Software\Opera GX Stable"),
        ];
        foreach (var browser in chromium)
        {
            var data = Path.Combine(local, browser.Data);
            // Older versions of Opera keep the cache directly in the data folder, without profiles.
            var roots = Subfolders(data, "Default").Concat(Subfolders(data, "Profile *")).Append(data)
                .SelectMany(p => new[] { "Cache", "Code Cache", "GPUCache" }.Select(c => Path.Combine(p, c)))
                .Where(Directory.Exists).ToArray();
            if (roots.Length > 0) yield return Browser(browser.Id, browser.Name, browser.Process, roots);
        }

        var firefox = Subfolders(Path.Combine(local, @"Mozilla\Firefox\Profiles"), "*")
            .Select(p => Path.Combine(p, "cache2")).Where(Directory.Exists).ToArray();
        if (firefox.Length > 0) yield return Browser("firefox", "Firefox", "firefox", firefox);
    }

    private static Category Browser(string id, string name, string process, string[] roots) =>
        new(id, Text.Get("browser.name", name), Text.Get("browser.note"), Mode.Files, roots)
        { Safe = true, Process = process };

    private static string[] Subfolders(string path, string pattern)
    {
        try { return Directory.Exists(path) ? Directory.GetDirectories(path, pattern) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
