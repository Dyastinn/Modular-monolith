using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;

namespace Yasda.Integration.Tests;

// Full-text search through the real API and a real PostgreSQL: words match as prefixes, accents don't matter, messages are searched
// (internal notes only for staff), and suggestions put the best article first.
[Collection("Integration")]
public class SearchTests(CustomWebAppFactory factory)
{
    private const string Agent = "agent@yasda.local", KbEditor = "editor@yasda.local", Requester = "requester@yasda.local";

    private sealed record Created(long Id);
    private sealed record TicketRow(long Id);
    private sealed record TicketPage(List<TicketRow> Items, int TotalCount);
    private sealed record Suggestion(long Id, string Title, string Summary);

    private static async Task<long> FileTicket(HttpClient client, string subject, string message)
    {
        var response = await client.PostAsJsonAsync("/api/tickets", new { subject, message });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    private static async Task<List<long>> TicketsFound(HttpClient client, string search)
    {
        var page = await client.GetFromJsonAsync<TicketPage>($"/api/tickets?pageSize=100&search={Uri.EscapeDataString(search)}");
        return page!.Items.Select(t => t.Id).ToList();
    }

    private static async Task<long> PublishArticle(HttpClient author, HttpClient editor, string title, string summary, string body, string visibility = "Public")
    {
        var response = await author.PostAsJsonAsync("/api/articles", new { title, summary, body, visibility });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await response.Content.ReadFromJsonAsync<Created>())!.Id;
        await KnowledgeApi.SubmitAndPublishAsync(author, editor, id);
        return id;
    }

    [Fact]
    public async Task A_word_found_as_a_prefix_matches_the_subject()
    {
        var requester = await factory.ClientFor(Requester);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var id = await FileTicket(requester, $"{word}printer is jammed", "Nothing else.");
        var agent = await factory.ClientFor(Agent);

        (await TicketsFound(agent, word[..6])).Should().Contain(id);
        (await TicketsFound(agent, word + "printer jam")).Should().Contain(id);
    }

    [Fact]
    public async Task Every_word_must_match()
    {
        var requester = await factory.ClientFor(Requester);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var id = await FileTicket(requester, $"{word} scanner", "Nothing else.");
        var agent = await factory.ClientFor(Agent);

        (await TicketsFound(agent, $"{word} scanner")).Should().Contain(id);
        (await TicketsFound(agent, $"{word} scanner nonexistentword")).Should().NotContain(id);
    }

    [Fact]
    public async Task Accents_do_not_matter_in_either_direction()
    {
        var requester = await factory.ClientFor(Requester);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var withAccent = await FileTicket(requester, $"{word} Peña can't sign in", "Nothing else.");
        var agent = await factory.ClientFor(Agent);

        (await TicketsFound(agent, $"{word} Pena")).Should().Contain(withAccent);
        (await TicketsFound(agent, $"{word} Peña")).Should().Contain(withAccent);
    }

    [Fact]
    public async Task The_text_of_a_message_is_searched_and_internal_notes_only_for_staff()
    {
        var requester = await factory.ClientFor(Requester);
        var agent = await factory.ClientFor(Agent);
        var inMessage = "zq" + Guid.NewGuid().ToString("N")[..8];
        var inNote = "zq" + Guid.NewGuid().ToString("N")[..8];
        var id = await FileTicket(requester, "Something is slow", $"It started after {inMessage}.");
        (await agent.PostAsJsonAsync($"/api/tickets/{id}/replies", new { body = $"Checking {inNote}.", isInternal = true })).EnsureSuccessStatusCode();

        (await TicketsFound(requester, inMessage)).Should().Contain(id);
        (await TicketsFound(agent, inMessage)).Should().Contain(id);
        (await TicketsFound(agent, inNote)).Should().Contain(id);
        (await TicketsFound(requester, inNote)).Should().NotContain(id);
    }

    [Fact]
    public async Task A_requester_searching_never_gets_someone_elses_ticket()
    {
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var someoneElse = await factory.ClientFor(await factory.CreateUserAsync("Requester"));
        var theirs = await FileTicket(someoneElse, $"{word} private", "Nothing else.");
        var requester = await factory.ClientFor(Requester);

        (await TicketsFound(requester, word)).Should().NotContain(theirs);
    }

    [Fact]
    public async Task A_search_cannot_inject_query_syntax()
    {
        var agent = await factory.ClientFor(Agent);

        foreach (var evil in new[] { "&", "| !", "a:* & (b", "'; DROP TABLE tickets.ticket; --", "\\", "<->" })
        {
            var response = await agent.GetAsync($"/api/tickets?search={Uri.EscapeDataString(evil)}");
            response.StatusCode.Should().Be(HttpStatusCode.OK, $"searching for {evil} must not fail");
        }
    }

    [Fact]
    public async Task Articles_are_found_by_a_word_in_the_body_too()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var id = await PublishArticle(author, editor, "How to reset a password", "Steps for resetting.", $"Open the portal and press {word}.");
        var requester = await factory.ClientFor(Requester);

        var published = await requester.GetFromJsonAsync<KnowledgeApi.PublishedPage>($"/api/kb/articles?search={word[..6]}");
        var staff = await author.GetFromJsonAsync<KnowledgeApi.StaffPage>($"/api/articles?search={word}");

        published!.Items.Should().ContainSingle(a => a.Id == id);
        staff!.Items.Should().ContainSingle(a => a.Id == id);
    }

    [Fact]
    public async Task Suggestions_put_the_best_article_first_and_find_it_with_any_word()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var inTitle = await PublishArticle(author, editor, $"Fixing the {word} printer", "Quick steps.", "Turn it off and on.");
        var inBody = await PublishArticle(author, editor, "General advice", "Quick steps.", $"If the {word} printer still fails, call us.");
        var requester = await factory.ClientFor(Requester);

        var suggestions = await requester.GetFromJsonAsync<List<Suggestion>>($"/api/kb/suggestions?text={Uri.EscapeDataString($"{word} printer unrelatedwords")}");

        suggestions!.Select(s => s.Id).Should().Equal(inTitle, inBody);
    }

    [Fact]
    public async Task Suggestions_hide_internal_articles_from_a_requester_but_not_from_staff()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var secret = await PublishArticle(author, editor, $"{word} escalation contacts", "Internal only.", "Numbers.", visibility: "Internal");
        var requester = await factory.ClientFor(Requester);

        var forRequester = await requester.GetFromJsonAsync<List<Suggestion>>($"/api/kb/suggestions?text={word}");
        var forAgent = await author.GetFromJsonAsync<List<Suggestion>>($"/api/kb/suggestions?text={word}");

        forRequester!.Should().BeEmpty();
        forAgent!.Select(s => s.Id).Should().Equal(secret);
    }

    [Fact]
    public async Task Suggestions_for_nothing_are_nothing()
    {
        var requester = await factory.ClientFor(Requester);

        var none = await requester.GetFromJsonAsync<List<Suggestion>>("/api/kb/suggestions?text=%20%20");
        var missing = await requester.GetFromJsonAsync<List<Suggestion>>("/api/kb/suggestions");

        none!.Should().BeEmpty();
        missing!.Should().BeEmpty();
    }
}
