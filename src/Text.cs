using System.Globalization;
using System.Text.Json;
using System.Windows.Markup;

namespace SystemCleanup;

/// <summary>Interface texts in the Windows language. English is used when there is no translation.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class Text(string key) : MarkupExtension
{
    private static readonly string[] Supported =
        ["en", "ru", "uk", "de", "fr", "es", "pt", "it", "pl", "tr", "zh", "ja"];

    private static Dictionary<string, string> _strings = [];

    static Text() => Use(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    public static string Language { get; private set; } = "en";
    public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;
    public static IReadOnlyList<string> Languages => Supported;

    public static void Use(string language)
    {
        Language = Supported.Contains(language) ? language : "en";
        Culture = CultureInfo.GetCultureInfo(Language);
        _strings = Load(Language);
    }

    public static Dictionary<string, string> Load(string language)
    {
        using var stream = typeof(Text).Assembly.GetManifestResourceStream(language + ".json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    public static string Get(string key, params object[] args) => string.Format(Culture, _strings[key], args);

    public override object ProvideValue(IServiceProvider services) =>
        key == "language" ? XmlLanguage.GetLanguage(Language) : Get(key);
}

public static class Format
{
    public static string Size(long bytes)
    {
        var units = Text.Get("units").Split(' ');
        double value = bytes;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1) { value /= 1024; unit++; }
        return value.ToString(unit < 3 ? "0" : "0.0", Text.Culture) + "\u00A0" + units[unit];
    }
}
