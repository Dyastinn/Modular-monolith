using System.Globalization;
using System.Text;

namespace Yasda.Shared.BuildingBlocks;

// Builds a CSV file (what a report downloads): a header line, then one line per row, each cell quoted when it needs to be.
public static class Csv
{
    public static string Build(string[] headers, IEnumerable<object?[]> rows)
    {
        var csv = new StringBuilder();
        AddLine(csv, headers);
        foreach (var row in rows)
            AddLine(csv, row);
        return csv.ToString();
    }

    private static void AddLine(StringBuilder csv, IEnumerable<object?> cells)
    {
        var texts = new List<string>();
        foreach (var cell in cells)
            texts.Add(Quote(TextOf(cell)));
        csv.Append(string.Join(",", texts)).Append("\r\n");
    }

    private static string TextOf(object? cell)
    {
        if (cell is null) return "";
        if (cell is DateTime time) return time.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        if (cell is DateOnly day) return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (cell is bool yesNo) return yesNo ? "yes" : "no";
        if (cell is IFormattable number) return number.ToString(null, CultureInfo.InvariantCulture);

        // A person typed this text (a subject, a name). A spreadsheet treats a cell that starts with = + - or @ as a formula, which
        // could run something when the file is opened; a leading apostrophe makes it plain text.
        var text = cell.ToString() ?? "";
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) return "'" + text;
        return text;
    }

    // A cell with a comma, a quote or a line break is wrapped in quotes, and quotes inside it are doubled.
    private static string Quote(string text)
    {
        if (!text.Contains(',') && !text.Contains('"') && !text.Contains('\n') && !text.Contains('\r')) return text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
