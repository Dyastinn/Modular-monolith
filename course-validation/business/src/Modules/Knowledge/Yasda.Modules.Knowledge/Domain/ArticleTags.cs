namespace Yasda.Modules.Knowledge.Domain;

// An article's tags: short lowercase words that group articles ("vpn", "new-hire") so readers can filter by them.
internal static class ArticleTags
{
    public const int MaxCount = 10;
    public const int MaxLength = 30;

    // What is kept: each tag trimmed and lowercased, empty ones dropped, repeats removed. A tag has letters, digits and hyphens only.
    public static string[] Clean(IEnumerable<string>? tags)
    {
        var cleaned = new List<string>();
        if (tags is null) return [];

        foreach (var tag in tags)
        {
            var text = tag.Trim().ToLowerInvariant();
            if (text.Length == 0) continue;
            if (text.Length > MaxLength || !text.All(IsAllowed))
                throw new Yasda.Shared.BuildingBlocks.DomainException(KnowledgeErrors.TagInvalid, $"\"{tag.Trim()}\" is not a valid tag.");
            if (!cleaned.Contains(text)) cleaned.Add(text);
        }

        if (cleaned.Count > MaxCount) throw new Yasda.Shared.BuildingBlocks.DomainException(KnowledgeErrors.TooManyTags);
        return cleaned.ToArray();
    }

    private static bool IsAllowed(char c)
    {
        return char.IsLetterOrDigit(c) || c == '-';
    }
}
