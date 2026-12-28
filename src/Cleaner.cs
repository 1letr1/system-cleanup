using System.Diagnostics;
using System.IO;

namespace SystemCleanup;

public enum Mode
{
    /// <summary>Every file inside the folder is deleted separately, the folders themselves stay.</summary>
    Files,
    /// <summary>
    /// A top-level folder is deleted as a whole. It is left alone if anything inside is recent or open.
    /// </summary>
    Entries,
    /// <summary>Top-level files are moved to the Recycle Bin.</summary>
    ToRecycleBin,
    RecycleBin,
}

public sealed record Category(string Id, string Name, string Description, Mode Mode, string[] Roots)
{
    /// <summary>Selected by default and available to automatic cleaning.</summary>
    public bool Safe { get; init; }
    public bool NeedsAdmin { get; init; }
    /// <summary>The category is left alone while this process is running.</summary>
    public string? Process { get; init; }
    public TimeSpan MinAge { get; init; }
    public string[]? Extensions { get; init; }
}

public sealed record JunkItem(string Path, long Size, bool IsDirectory);

public sealed record ScanResult(IReadOnlyList<JunkItem> Items, long Size);

public sealed record CleanResult(long Freed, long Recycled, int Skipped)
{
    public static readonly CleanResult Empty = new(0, 0, 0);
    public CleanResult Add(CleanResult other) =>
        new(Freed + other.Freed, Recycled + other.Recycled, Skipped + other.Skipped);
}

public static class Cleaner
{
    // Links and junctions are not followed: they may lead to unrelated files.
    private static readonly EnumerationOptions Shallow = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private static readonly EnumerationOptions Strict = new()
    {
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
    };

    public static bool IsBlocked(Category category)
    {
        if (category.Process is null) return false;
        var processes = Process.GetProcessesByName(category.Process);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    public static ScanResult Scan(Category category)
    {
        if (category.Mode == Mode.RecycleBin) 
            return new(RecycleBin.List(category.Roots[0]), Shell.RecycleBinSize(category.Roots[0]));

        var cutoff = DateTime.UtcNow - category.MinAge;
        var items = new List<JunkItem>();
        foreach (var root in category.Roots.Where(IsSafeRoot))
        {
            var directory = new DirectoryInfo(root);
            if (!directory.Exists || IsLink(directory)) continue;

            if (category.Mode == Mode.Files)
                ScanFiles(directory, category, cutoff, items);
            else
                ScanTopLevel(directory, category, cutoff, items);
        }
        return new(items, items.Sum(i => i.Size));
    }

    /// <summary>Splits the findings by drive so that each drive can be cleaned separately.</summary>
    public static IEnumerable<(string Drive, ScanResult Scan)> ByDrive(Category category, ScanResult scan) =>
        category.Mode == Mode.RecycleBin
            ? [(DriveOf(category.Roots[0]), scan)]
            : scan.Items.GroupBy(i => DriveOf(i.Path))
                .Select(g => (g.Key, new ScanResult(g.ToList(), g.Sum(i => i.Size))));

    public static string DriveOf(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetPathRoot(path)!).TrimEnd('\\').ToUpperInvariant();

    /// <summary>Deletes only what the scan found, and checks the age once more.</summary>
    public static CleanResult Clean(Category category, ScanResult scan)
    {
        if (IsBlocked(category)) return CleanResult.Empty with { Skipped = 1 };
        if (category.Mode == Mode.RecycleBin)
        {
            if (scan.Size == 0) return CleanResult.Empty;
            // Windows empties the whole bin, so anything added since the user agreed must stop it.
            if (Shell.RecycleBinSize(category.Roots[0]) != scan.Size) return CleanResult.Empty with { Skipped = 1 };
            return Shell.EmptyRecycleBin(category.Roots[0])
                ? CleanResult.Empty with { Freed = scan.Size }
                : CleanResult.Empty with { Skipped = 1 };
        }

        var cutoff = DateTime.UtcNow - category.MinAge;
        long freed = 0, recycled = 0;
        var skipped = 0;
        foreach (var item in scan.Items)
        {
            try
            {
                if (!StillJunk(item, category, cutoff)) { skipped++; continue; }

                if (category.Mode == Mode.ToRecycleBin)
                {
                    if (Shell.MoveToRecycleBin(item.Path)) recycled += item.Size; else skipped++;
                    continue;
                }

                if (!item.IsDirectory) DeleteFile(item.Path);
                else if (DeleteDirectory(item.Path) is { } left)
                {
                    freed += item.Size - left;
                    skipped++;
                    continue;
                }
                freed += item.Size;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                skipped++;
            }
        }
        return new(freed, recycled, skipped);
    }

    /// <summary>
    /// Guards against odd values of TEMP and the like: the drive root, the profile,
    /// system and personal folders, and anything that contains them must never be cleaned.
    /// </summary>
    public static bool IsSafeRoot(string root)
    {
        if (!Path.IsPathFullyQualified(root)) return false;
        var full = Normalize(root);
        if (full == Normalize(Path.GetPathRoot(full)!)) return false;

        Environment.SpecialFolder[] guarded =
        [
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos,
        ];
        return !guarded
            .Select(Environment.GetFolderPath)
            .Where(p => p.Length > 0)
            .Any(p => Normalize(p).StartsWith(full, StringComparison.OrdinalIgnoreCase));
    }

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;

    private static void ScanFiles(DirectoryInfo root, Category category, DateTime cutoff, List<JunkItem> items)
    {
        var pending = new Stack<DirectoryInfo>([root]);
        while (pending.TryPop(out var directory))
        {
            try
            {
                foreach (var entry in directory.EnumerateFileSystemInfos("*", Shallow))
                {
                    if (entry is DirectoryInfo child) pending.Push(child);
                    else if (entry is FileInfo file && Matches(file, category, cutoff))
                        items.Add(new(file.FullName, file.Length, false));
                }
            }
            catch (IOException) { } // the folder disappeared during the scan
        }
    }

    private static void ScanTopLevel(DirectoryInfo root, Category category, DateTime cutoff, List<JunkItem> items)
    {
        try
        {
            foreach (var entry in root.EnumerateFileSystemInfos("*", Shallow))
            {
                if (entry is FileInfo file)
                {
                    if (Matches(file, category, cutoff)) items.Add(new(file.FullName, file.Length, false));
                }
                else if (category.Mode == Mode.Entries && MeasureIfOld((DirectoryInfo)entry, cutoff) is { } size)
                {
                    items.Add(new(entry.FullName, size, true));
                }
            }
        }
        catch (IOException) { }
    }

    private static bool Matches(FileInfo file, Category category, DateTime cutoff)
    {
        try
        {
            return file.Exists && Newest(file) <= cutoff
                && (category.Extensions is null
                    || category.Extensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Folder size, or null if anything inside is recent or inaccessible.</summary>
    private static long? MeasureIfOld(DirectoryInfo root, DateTime cutoff)
    {
        try
        {
            if (Newest(root) > cutoff) return null;
            long size = 0;
            var pending = new Stack<DirectoryInfo>([root]);
            while (pending.TryPop(out var directory))
            {
                foreach (var entry in directory.EnumerateFileSystemInfos("*", Strict))
                {
                    if (Newest(entry) > cutoff) return null;
                    if (IsLink(entry)) continue;
                    if (entry is DirectoryInfo child) pending.Push(child);
                    else size += ((FileInfo)entry).Length;
                }
            }
            return size;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // Extracted files can have an old modification date, so the creation date counts too.
    private static DateTime Newest(FileSystemInfo entry) =>
        entry.CreationTimeUtc > entry.LastWriteTimeUtc ? entry.CreationTimeUtc : entry.LastWriteTimeUtc;

    private static bool IsLink(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static bool StillJunk(JunkItem item, Category category, DateTime cutoff)
    {
        var root = category.Roots.First(r => item.Path.StartsWith(Normalize(r), StringComparison.OrdinalIgnoreCase));
        var stop = Normalize(root);
        // shortcut: there is a tiny window between the link check and the deletion;
        // only deleting through handles (NtCreateFile) would close it.
        for (var parent = Path.GetDirectoryName(item.Path);
             parent is not null && Normalize(parent).Length >= stop.Length;
             parent = Path.GetDirectoryName(parent))
        {
            if (File.GetAttributes(parent).HasFlag(FileAttributes.ReparsePoint)) return false;
        }

        if (item.IsDirectory)
        {
            var directory = new DirectoryInfo(item.Path);
            return directory.Exists && !IsLink(directory) && MeasureIfOld(directory, cutoff) is not null;
        }
        var file = new FileInfo(item.Path);
        return file.Exists && !IsLink(file) && Matches(file, category, cutoff);
    }

    private static void DeleteFile(string path)
    {
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReadOnly))
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        File.Delete(path);
    }

    /// <summary>Returns null, or the size of what is left if something inside could not be deleted.</summary>
    private static long? DeleteDirectory(string path)
    {
        // Windows refuses to rename a folder while any file inside it is open.
        // This keeps the folder of a running program whole instead of half deleted.
        var doomed = path + "." + Path.GetRandomFileName();
        Directory.Move(path, doomed);

        try
        {
            var pending = new Stack<DirectoryInfo>([new DirectoryInfo(doomed)]);
            while (pending.TryPop(out var directory))
            {
                foreach (var entry in directory.GetFileSystemInfos("*", Strict))
                {
                    if (IsLink(entry))
                    {
                        entry.Delete(); // removes the link itself, its target stays
                        continue;
                    }
                    if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                        entry.Attributes &= ~FileAttributes.ReadOnly;
                    if (entry is DirectoryInfo child) pending.Push(child);
                }
            }
            Directory.Delete(doomed, recursive: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new DirectoryInfo(doomed).EnumerateFiles("*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            }).Sum(f => f.Length);
        }
    }
}
