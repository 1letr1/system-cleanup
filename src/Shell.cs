using System.Runtime.InteropServices;

namespace SystemCleanup;

/// <summary>Windows calls that have no ready-made .NET method.</summary>
internal static class Shell
{
    public static long RecycleBinSize(string drive)
    {
        var info = new RecycleBinInfo { Size = Marshal.SizeOf<RecycleBinInfo>() };
        return SHQueryRecycleBin(drive, ref info) == 0 ? info.Bytes : 0;
    }

    public static bool EmptyRecycleBin(string drive)
    {
        const int noConfirmation = 1, noProgress = 2, noSound = 4;
        return SHEmptyRecycleBin(0, drive, noConfirmation | noProgress | noSound) == 0;
    }

    public static bool MoveToRecycleBin(string path)
    {
        // WantNukeWarning: if a file does not fit in the bin, Windows asks instead of erasing it silently.
        const ushort silent = 0x4, noConfirmation = 0x10, allowUndo = 0x40, noErrorUi = 0x400, wantNukeWarning = 0x4000;
        var operation = new FileOperation
        {
            Function = 3, // FO_DELETE
            From = path + "\0",
            Flags = silent | noConfirmation | allowUndo | noErrorUi | wantNukeWarning,
        };
        return SHFileOperation(ref operation) == 0 && !operation.Aborted;
    }

    public static string? DownloadsFolder()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        return SHGetKnownFolderPath(id, 0, 0, out var path) == 0 ? path : null;
    }

    public static void UseDarkTitleBar(nint window, int captionColor)
    {
        var dark = 1;
        DwmSetWindowAttribute(window, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(window, 35, ref captionColor, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleBinInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref RecycleBinInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(nint window, string? root, int flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref FileOperation operation);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(
        in Guid id, uint flags, nint token, [MarshalAs(UnmanagedType.LPWStr)] out string path);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
