using System.Text.RegularExpressions;
using SystemCleanup;
using Xunit;

public sealed class TextTests
{
    [Fact]
    public void Every_language_has_the_same_keys_and_placeholders()
    {
        var english = Text.Load("en");
        foreach (var language in Text.Languages)
        {
            var strings = Text.Load(language);
            Assert.Equal(english.Keys.Order(), strings.Keys.Order());
            foreach (var (key, value) in strings)
            {
                Assert.False(string.IsNullOrWhiteSpace(value), $"{language}: {key}");
                Assert.True(Placeholders(english[key]) == Placeholders(value), $"{language}: {key}");
            }
            Assert.Equal(5, strings["units"].Split(' ').Length);
        }
    }

    [Fact]
    public void Unknown_language_falls_back_to_english()
    {
        var before = Text.Language;
        Text.Use("xx");
        Assert.Equal("en", Text.Language);
        Assert.Equal("Clean", Text.Get("clean"));
        Text.Use(before);
    }

    private static string Placeholders(string text) =>
        string.Concat(Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Order());
}
