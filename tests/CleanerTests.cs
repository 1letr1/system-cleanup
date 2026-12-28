using System.Diagnostics;
using System.IO;
using SystemCleanup;
using Xunit;

public sealed class CleanerTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "cleanup-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;

    public CleanerTests()
    {
        _root = Path.Combine(_base, "root");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        foreach (var link in new DirectoryInfo(_base)
            .GetDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Where(d => d.LinkTarget is not null)) link.Delete();
        Directory.Delete(_base, recursive: true);
    }

    private Category Make(Mode mode, int days = 3) =>
        new("test", "Test", "", mode, [_root]) { MinAge = TimeSpan.FromDays(days) };

    private string Add(string relative, int ageDays, string? under = null)
    {
        var path = Path.Combine(under ?? _root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[100]);
        Age(new FileInfo(path), ageDays);
        return path;
    }

    private static void Age(FileSystemInfo entry, int days)
    {
        entry.CreationTimeUtc = entry.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-days);
    }

    private string Folder(string name, int ageDays)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        Age(new DirectoryInfo(path), ageDays);
        return path;
    }

    private static void Junction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{target}\"")
        { CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public void Removes_old_entries_and_keeps_fresh_ones()
    {
        var oldFile = Add("old.tmp", 10);
        var freshFile = Add("fresh.tmp", 0);
        var oldInside = Add(@"old\a\b.tmp", 10);
        Age(new DirectoryInfo(Path.Combine(_root, @"old\a")), 10);
        Folder("old", 10);
        var stale = Add(@"mixed\old.tmp", 10);
        Add(@"mixed\fresh.tmp", 0);
        Folder("mixed", 10);

        var category = Make(Mode.Entries);
        var scan = Cleaner.Scan(category);
        Assert.Equal(200, scan.Size);
        Assert.Equal(new CleanResult(200, 0, 0), Cleaner.Clean(category, scan));

        Assert.False(File.Exists(oldFile));
        Assert.False(File.Exists(oldInside));
        Assert.True(File.Exists(freshFile));
        Assert.True(File.Exists(stale));
        Assert.True(Directory.Exists(_root));
    }

    [Theory]
    [InlineData(Mode.Files)]
    [InlineData(Mode.Entries)]
    public void Never_deletes_through_a_junction(Mode mode)
    {
        var precious = Add("precious.txt", 10, Path.Combine(_base, "outside"));
        Folder("folder", 10);
        Junction(Path.Combine(_root, "direct"), Path.Combine(_base, "outside"));
        Junction(Path.Combine(_root, @"folder\nested"), Path.Combine(_base, "outside"));

        // Возраст 0, чтобы папка со ссылкой внутри точно попала под удаление.
        var category = Make(mode, days: 0);
        Cleaner.Clean(category, Cleaner.Scan(category));

        Assert.True(File.Exists(precious));
        if (mode == Mode.Entries) Assert.Empty(Directory.GetDirectories(_root, "folder*"));
    }

    [Fact]
    public void Skips_an_item_when_its_parent_became_a_junction_after_the_scan()
    {
        var file = Add(@"sub\file.tmp", 10);
        var precious = Add("file.tmp", 10, Path.Combine(_base, "outside"));
        var category = Make(Mode.Files);
        var scan = Cleaner.Scan(category);
        Directory.Delete(Path.GetDirectoryName(file)!, true);
        Junction(Path.Combine(_root, "sub"), Path.Combine(_base, "outside"));

        Assert.Equal(1, Cleaner.Clean(category, scan).Skipped);
        Assert.True(File.Exists(precious));
    }

    [Fact]
    public void Leaves_a_folder_whole_while_one_of_its_files_is_open()
    {
        var open = Add(@"app\open.dll", 10);
        var other = Add(@"app\other.dat", 10);
        Folder("app", 10);
        var category = Make(Mode.Entries);
        var scan = Cleaner.Scan(category);
        Assert.Single(scan.Items);

        using (File.OpenRead(open))
            Assert.Equal(new CleanResult(0, 0, 1), Cleaner.Clean(category, scan));
        Assert.True(File.Exists(open));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void Skips_an_item_that_changed_after_the_scan()
    {
        var file = Add("file.tmp", 10);
        var category = Make(Mode.Files);
        var scan = Cleaner.Scan(category);
        File.AppendAllText(file, "new");

        Assert.Equal(1, Cleaner.Clean(category, scan).Skipped);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Removes_read_only_files()
    {
        var loose = Add("ro.tmp", 10);
        var inside = Add(@"dir\ro.tmp", 10);
        File.SetAttributes(loose, FileAttributes.ReadOnly);
        File.SetAttributes(inside, FileAttributes.ReadOnly);
        Folder("dir", 10);
        var category = Make(Mode.Entries);

        Assert.Equal(0, Cleaner.Clean(category, Cleaner.Scan(category)).Skipped);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void Installer_scan_takes_only_matching_top_level_files()
    {
        var setup = Add("setup.EXE", 100);
        Add("photo.jpg", 100);
        Add("new.exe", 1);
        Add(@"portable\app.exe", 100);
        var category = Make(Mode.ToRecycleBin, 90) with { Extensions = [".exe", ".msi"] };

        Assert.Equal(setup, Assert.Single(Cleaner.Scan(category).Items).Path);
    }

    [Fact]
    public void Does_not_touch_a_category_while_its_program_is_running()
    {
        var file = Add("cache.bin", 10);
        using var self = Process.GetCurrentProcess();
        var category = Make(Mode.Files) with { Process = self.ProcessName };

        Assert.Equal(1, Cleaner.Clean(category, Cleaner.Scan(category)).Skipped);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Refuses_dangerous_roots()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var root in new[]
        {
            "", "Temp", @"C:\", @"C:\Users", profile, profile + @"\", profile.ToUpperInvariant(),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        }) Assert.False(Cleaner.IsSafeRoot(root), root);

        Assert.True(Cleaner.IsSafeRoot(_root));
        Assert.All(Catalog.Build().Where(c => c.Mode != Mode.RecycleBin).SelectMany(c => c.Roots), r => Assert.True(Cleaner.IsSafeRoot(r), r));
    }

    [Fact]
    public void Splits_findings_by_drive()
    {
        var scan = new ScanResult([new(@"C:\a", 1, false), new(@"d:\b", 2, false), new(@"D:\c", 4, false)], 7);
        Assert.Equal([("C:", 1L), ("D:", 6L)],
            Cleaner.ByDrive(Make(Mode.Files), scan).Select(d => (d.Drive, d.Scan.Size)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Reads_original_names_from_the_recycle_bin(long version)
    {
        const string path = @"D:\Фото\отпуск.zip";
        var name = System.Text.Encoding.Unicode.GetBytes(path + "\0");
        byte[] data = [.. BitConverter.GetBytes(version), .. BitConverter.GetBytes(5000L), .. new byte[8],
            .. version == 2 ? BitConverter.GetBytes(path.Length + 1) : [], .. name];

        Assert.Equal(new JunkItem(path, 5000, false), RecycleBin.Parse(data));
        Assert.Null(RecycleBin.Parse(new byte[10]));
    }
}
