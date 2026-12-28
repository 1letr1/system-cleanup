using System.IO;
using System.Security.Principal;
using System.Text;

namespace SystemCleanup;

/// <summary>Читает исходные имена файлов в корзине. Нужны только для подсказок.</summary>
public static class RecycleBin
{
    public static IReadOnlyList<JunkItem> List(string drive)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var folder = Path.Combine(drive, "$Recycle.Bin", identity.User!.Value);
        var items = new List<JunkItem>();
        try
        {
            if (!Directory.Exists(folder)) return items;
            foreach (var file in Directory.EnumerateFiles(folder, "$I*", new EnumerationOptions { AttributesToSkip = 0 }))
            {
                try
                {
                    if (Parse(File.ReadAllBytes(file)) is { } item) items.Add(item);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return items;
    }

    /// <summary>Формат: версия, размер, дата удаления по 8 байт, затем исходный путь в UTF-16.</summary>
    public static JunkItem? Parse(byte[] data)
    {
        if (data.Length < 28) return null;
        // С Windows 10 (версия 2) перед путём записана его длина.
        var start = BitConverter.ToInt64(data, 0) == 2 ? 28 : 24;
        var path = Encoding.Unicode.GetString(data, start, (data.Length - start) / 2 * 2).Split('\0')[0];
        return path.Length == 0 ? null : new(path, BitConverter.ToInt64(data, 8), false);
    }
}
