using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;

namespace Yasda.Integration.Tests;

// An article body is HTML. The editor only sends formatting, but the API cannot trust the editor: it cleans every body before it
// is saved, and readers get the cleaned text.
[Collection("Integration")]
public class KnowledgeBodyTests(CustomWebAppFactory factory)
{
    private const string Agent = "agent@yasda.local", KbEditor = "editor@yasda.local", Requester = "requester@yasda.local";

    private const string Hostile =
        "<h2>Steps</h2><p onclick=\"alert(1)\">Open <strong>Settings</strong>.</p><script>alert(2)</script>" +
        "<img src=\"x\" onerror=\"alert(3)\"><p><a href=\"javascript:alert(4)\">Click</a> or <a href=\"https://example.com/help\">read more</a></p>";

    private sealed record Created(long Id);

    private static async Task<HttpResponseMessage> Post(HttpClient client, string title, string body)
    {
        return await client.PostAsJsonAsync("/api/articles", new { title, summary = "A short summary.", body, visibility = "Public" });
    }

    [Fact]
    public async Task A_body_is_cleaned_before_it_is_saved_and_readers_get_the_clean_text()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var requester = await factory.ClientFor(Requester);
        var response = await Post(author, KnowledgeApi.UniqueTitle("Hostile"), Hostile);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await response.Content.ReadFromJsonAsync<Created>())!.Id;
        await KnowledgeApi.SubmitAndPublishAsync(author, editor, id);

        var saved = await author.GetFromJsonAsync<KnowledgeApi.ArticleView>($"/api/articles/{id}");
        var read = await requester.GetFromJsonAsync<KnowledgeApi.PublishedArticle>($"/api/kb/articles/{id}");

        foreach (var body in new[] { saved!.Body, read!.Body })
        {
            body.Should().Contain("<h2>Steps</h2>").And.Contain("<strong>Settings</strong>").And.Contain("href=\"https://example.com/help\"");
            body.Should().NotContain("<script").And.NotContain("onclick").And.NotContain("onerror").And.NotContain("<img").And.NotContain("javascript:");
        }
    }

    [Fact]
    public async Task An_edit_is_cleaned_too()
    {
        var author = await factory.ClientFor(Agent);
        var id = await KnowledgeApi.CreateAsync(author);

        var response = await author.PutAsJsonAsync($"/api/articles/{id}", new { title = KnowledgeApi.UniqueTitle("Edited"), summary = "Another summary.", body = Hostile, visibility = "Public" });
        var saved = await author.GetFromJsonAsync<KnowledgeApi.ArticleView>($"/api/articles/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        saved!.Body.Should().NotContain("<script").And.NotContain("onerror");
    }

    [Theory]
    [InlineData("<p><br></p>")]
    [InlineData("<script>alert(1)</script>")]
    public async Task A_body_with_nothing_to_read_is_refused_with_its_code(string body)
    {
        var author = await factory.ClientFor(Agent);

        var response = await Post(author, KnowledgeApi.UniqueTitle("Empty"), body);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().Contain("KNOWLEDGE-0011");
    }

    // PostgreSQL's own text parser skips tags and entities, so the search needs no extra step; this keeps it that way.
    [Fact]
    public async Task Search_reads_the_words_of_a_body_and_not_its_tags()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var requester = await factory.ClientFor(Requester);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var title = KnowledgeApi.UniqueTitle("Markup");
        var id = (await (await Post(author, title, $"<h2>Steps</h2><p>Press <strong>{word}</strong>.</p>")).Content.ReadFromJsonAsync<Created>())!.Id;
        await KnowledgeApi.SubmitAndPublishAsync(author, editor, id);

        var byWord = await requester.GetFromJsonAsync<KnowledgeApi.PublishedPage>($"/api/kb/articles?search={word}");
        var byTagName = await requester.GetFromJsonAsync<KnowledgeApi.PublishedPage>($"/api/kb/articles?search=strong");

        byWord!.Items.Should().ContainSingle(a => a.Id == id);
        byTagName!.Items.Should().NotContain(a => a.Id == id);
    }
}
