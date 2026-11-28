using System.Net;
using AngleSharp.Html.Dom;
using Ganss.Xss;

namespace Yasda.Modules.Knowledge.Features;

// An article's body is HTML from the editor, but the editor is only the browser's half: anyone can send the API anything. So
// every body is cleaned here before it is saved, and only this short list of formatting is kept. A body is shown to readers as
// HTML, so this is what stands between an author and every reader's browser.
internal static class ArticleHtml
{
    private static readonly HtmlSanitizer Formatting = FormattingOnly();
    private static readonly HtmlSanitizer TextOnly = NoTags();

    // The cleaned body, or "" when nothing is left to read (an empty editor sends "<p><br></p>").
    public static string Clean(string html)
    {
        var cleaned = Formatting.Sanitize(html ?? "").Trim();
        if (Text(cleaned).Length == 0) return "";
        return cleaned;
    }

    private static string Text(string html)
    {
        var withoutTags = TextOnly.Sanitize(html);
        return WebUtility.HtmlDecode(withoutTags).Trim();
    }

    private static HtmlSanitizer FormattingOnly()
    {
        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedTags.Clear();
        foreach (var tag in new[] { "p", "br", "h2", "h3", "strong", "em", "ul", "ol", "li", "blockquote", "a" })
            sanitizer.AllowedTags.Add(tag);

        // A link may have an address and nothing else: no style, no class, no event handler.
        sanitizer.AllowedAttributes.Clear();
        sanitizer.AllowedAttributes.Add("href");
        sanitizer.AllowedClasses.Clear();
        sanitizer.AllowedCssProperties.Clear();

        sanitizer.AllowedSchemes.Clear();
        foreach (var scheme in new[] { "http", "https", "mailto" })
            sanitizer.AllowedSchemes.Add(scheme);

        // A link out of the app must not be able to reach back into it.
        sanitizer.PostProcessNode += (_, e) =>
        {
            if (e.Node is IHtmlAnchorElement link) link.SetAttribute("rel", "noopener noreferrer");
        };
        return sanitizer;
    }

    private static HtmlSanitizer NoTags()
    {
        var sanitizer = new HtmlSanitizer { KeepChildNodes = true };
        sanitizer.AllowedTags.Clear();
        sanitizer.AllowedAttributes.Clear();
        return sanitizer;
    }
}
