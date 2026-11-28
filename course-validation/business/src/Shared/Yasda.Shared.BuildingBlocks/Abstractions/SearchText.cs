namespace Yasda.Shared.BuildingBlocks;

// For the SQL functions' ILIKE '%' || p_search || '%': trimmed, null when blank, and with LIKE's own wildcards escaped,
// so a search for "50%" finds "50%" instead of everything that contains "50".
public static class SearchText
{
    private const int MostWords = 10;
    private const int LongestWord = 40;

    public static string? ForLike(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return text.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
    }

    // For full-text search with PostgreSQL's to_tsquery: every word, each matching as a prefix, all of them required.
    // "pri jam" becomes "pri:* & jam:*", which finds "printer" and "paper jam". null when there is no word.
    // The words keep only letters and digits, so nothing a person types can become query syntax.
    public static string? ForTsQuery(string? text)
    {
        var words = WordsOf(text);
        if (words.Count == 0) return null;
        return string.Join(" & ", words.Select(w => w + ":*"));
    }

    // The same words, but any one of them is enough: for suggestions, where "printer jam" should still find an article about printers.
    public static string? ForAnyWord(string? text)
    {
        var words = WordsOf(text);
        if (words.Count == 0) return null;
        return string.Join(" | ", words.Select(w => w + ":*"));
    }

    private static List<string> WordsOf(string? text)
    {
        var words = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return words;

        var current = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                current.Append(c);
                continue;
            }
            AddWord(words, current);
        }
        AddWord(words, current);
        return words;
    }

    // Ends the word being collected, if there is one. Long words are cut, and only the first few words count.
    private static void AddWord(List<string> words, System.Text.StringBuilder current)
    {
        if (current.Length == 0) return;
        if (words.Count < MostWords)
        {
            var word = current.ToString();
            if (word.Length > LongestWord) word = word[..LongestWord];
            words.Add(word);
        }
        current.Clear();
    }
}
