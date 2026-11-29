using AwesomeAssertions;

namespace Yasda.Web.UnitTests;

// Every theme in app.css must stay readable: the text colors pass WCAG AA (4.5 to 1) on the page and on a hovered row,
// and the lines pass 3 to 1. The colors are read from the stylesheet itself, so a changed token is checked.
public class ThemeContrastTests
{
    private static string Css()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null)
        {
            var file = Path.Combine(folder.FullName, "src", "Yasda.Web", "wwwroot", "css", "app.css");
            if (File.Exists(file)) return File.ReadAllText(file);
            folder = folder.Parent;
        }
        throw new FileNotFoundException("app.css was not found above " + AppContext.BaseDirectory);
    }

    // The tokens of one block, such as ":root {" or ":root[data-theme=\"dark\"] {", as name -> "#RRGGBB".
    private static Dictionary<string, string> Tokens(string css, string selector)
    {
        var start = css.IndexOf(selector + " {", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the stylesheet has a block for " + selector);
        var end = css.IndexOf('}', start);
        var tokens = new Dictionary<string, string>();
        foreach (var line in css[start..end].Split('\n'))
        {
            var text = line.Trim();
            if (!text.StartsWith("--", StringComparison.Ordinal) || !text.Contains(": #")) continue;
            var parts = text.TrimEnd(';').Split(": ");
            tokens[parts[0]] = parts[1];
        }
        return tokens;
    }

    private static double Brightness(string hex)
    {
        var red = Channel(hex.Substring(1, 2));
        var green = Channel(hex.Substring(3, 2));
        var blue = Channel(hex.Substring(5, 2));
        return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
    }

    private static double Channel(string twoHexDigits)
    {
        var value = Convert.ToInt32(twoHexDigits, 16) / 255.0;
        if (value <= 0.03928) return value / 12.92;
        return Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static double Contrast(string first, string second)
    {
        var a = Brightness(first);
        var b = Brightness(second);
        var lighter = Math.Max(a, b);
        var darker = Math.Min(a, b);
        return (lighter + 0.05) / (darker + 0.05);
    }

    [Theory]
    [InlineData(":root")]
    [InlineData(":root[data-theme=\"light\"]")]
    [InlineData(":root[data-theme=\"dark\"]")]
    public void Every_text_color_passes_AA_on_the_page_and_on_a_hovered_row(string theme)
    {
        var tokens = Tokens(Css(), theme);

        foreach (var name in new[] { "--text", "--text-muted", "--link", "--visited", "--error", "--risk" })
        {
            Contrast(tokens[name], tokens["--bg"]).Should().BeGreaterThanOrEqualTo(4.5, $"{name} on the page in {theme}");
            Contrast(tokens[name], tokens["--row-hover"]).Should().BeGreaterThanOrEqualTo(4.5, $"{name} on a hovered row in {theme}");
        }
    }

    [Theory]
    [InlineData(":root")]
    [InlineData(":root[data-theme=\"light\"]")]
    [InlineData(":root[data-theme=\"dark\"]")]
    public void Lines_and_text_in_a_field_can_be_seen(string theme)
    {
        var tokens = Tokens(Css(), theme);

        Contrast(tokens["--line"], tokens["--bg"]).Should().BeGreaterThanOrEqualTo(3, "lines on the page in " + theme);
        Contrast(tokens["--line"], tokens["--surface-input"]).Should().BeGreaterThanOrEqualTo(3, "a field's border in " + theme);
        Contrast(tokens["--text"], tokens["--surface-input"]).Should().BeGreaterThanOrEqualTo(4.5, "text in a field in " + theme);
        Contrast(tokens["--link"], tokens["--surface-input"]).Should().BeGreaterThanOrEqualTo(4.5, "a link in a field's box in " + theme);
    }
}
