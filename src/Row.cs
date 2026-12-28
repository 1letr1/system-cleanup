using System.ComponentModel;
using System.IO;
using System.Windows.Media;

namespace SystemCleanup;

public sealed record FileLine(string Path, string Size);

/// <summary>Одна категория на одном диске.</summary>
public sealed class Row(Category category, string drive, ScanResult scan, bool blocked) : INotifyPropertyChanged
{
    private const int FilesInTooltip = 6, PathLength = 60;

    // Цвет закреплён за категорией, чтобы не менялся от фильтра и порядка строк.
    private static readonly Dictionary<string, (Brush Full, Brush Faded)> Colors = new()
    {
        ["bin"] = Pair(0x33, 0x8C, 0xED), ["temp"] = Pair(0xE7, 0x66, 0x24), ["browser"] = Pair(0x00, 0xA8, 0x88),
        ["dumps"] = Pair(0xD2, 0x8E, 0x05), ["shaders"] = Pair(0xE2, 0x4D, 0x8B), ["packages"] = Pair(0x0A, 0xAC, 0x23),
        ["installers"] = Pair(0x98, 0x87, 0xEF), ["windows"] = Pair(0xEB, 0x62, 0x63),
    };
    private static readonly List<string> Order = [.. Colors.Keys];

    private bool _selected = category.Safe && !blocked;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Category Category => category;
    public ScanResult Scan => scan;
    public string Drive => drive;
    public string Name => category.Name;
    public string Title => $"{category.Name} · {Text.Get("drive", drive)}";
    public string Note => blocked ? Text.Get("browser.blocked") : category.Description;
    public string Size => Format.Size(scan.Size);
    public string OpenLabel => Text.Get("open.label", category.Name);
    public bool CanSelect => !blocked;
    public int ColorOrder => Order.IndexOf(ColorKey);
    public Brush Swatch => Selected ? Colors[ColorKey].Full : Colors[ColorKey].Faded;

    public IReadOnlyList<FileLine> Files { get; } = scan.Items.OrderByDescending(i => i.Size).Take(FilesInTooltip)
        .Select(i => new FileLine(Shorten(i.Path), Format.Size(i.Size))).ToList();
    public string More => scan.Items.Count > FilesInTooltip ? Text.Get("more", scan.Items.Count - FilesInTooltip) : "";

    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            PropertyChanged?.Invoke(this, new(nameof(Selected)));
            PropertyChanged?.Invoke(this, new(nameof(Swatch)));
        }
    }

    private string ColorKey => category.Process is not null ? "browser"
        : category.NeedsAdmin ? "windows" : category.Id;

    private static string Shorten(string path) => path.Length <= PathLength
        ? path
        : Path.GetPathRoot(path) + "…" + path[^(PathLength - 4)..];

    private static (Brush, Brush) Pair(byte r, byte g, byte b)
    {
        var full = new SolidColorBrush(Color.FromRgb(r, g, b));
        var faded = new SolidColorBrush(Color.FromRgb(r, g, b)) { Opacity = 0.5 };
        full.Freeze();
        faded.Freeze();
        return (full, faded);
    }
}
