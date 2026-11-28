using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Dapper;

namespace Yasda.Integration.Tests;

// Tags, "Was this helpful?" votes and review dates through the real API and a real database.
[Collection("Integration")]
public class KnowledgeExtrasTests(CustomWebAppFactory factory)
{
    private const string Agent = "agent@yasda.local", KbEditor = "editor@yasda.local", Requester = "requester@yasda.local", Admin = "admin@yasda.local";

    private static readonly string[] BadTags = ["two words"];

    private sealed record TagRow(string Tag, long Articles);
    private sealed record Row(long Id, string Title, string[] Tags);
    private sealed record Page(List<Row> Items, int TotalCount);
    private sealed record StaffRow(long Id, string Title, string[] Tags, DateTime? ReviewedUtc, bool ReviewDue);
    private sealed record StaffPage(List<StaffRow> Items, int TotalCount);
    private sealed record Published(long Id, string[] Tags, bool? MyVote);
    private sealed record Detail(string[] Tags, DateTime? ReviewedUtc, bool ReviewDue, long HelpfulVotes, long UnhelpfulVotes);
    private sealed record Created(long Id);
    private sealed record Settings(int? ReviewAfterMonths);

    private static async Task<long> CreateArticle(HttpClient author, string title, string[] tags, string visibility = "Public")
    {
        var response = await author.PostAsJsonAsync("/api/articles", new { title, summary = "A short summary.", body = "A body.", visibility, tags });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    private static async Task<long> PublishArticle(HttpClient author, HttpClient editor, string title, string[] tags, string visibility = "Public")
    {
        var id = await CreateArticle(author, title, tags, visibility);
        await KnowledgeApi.SubmitAndPublishAsync(author, editor, id);
        return id;
    }

    private static string UniqueTag() => "t" + Guid.NewGuid().ToString("N")[..10];

    private static async Task<HttpResponseMessage> Vote(HttpClient client, long id, bool helpful)
    {
        return await client.PutAsJsonAsync($"/api/kb/articles/{id}/vote", new { helpful });
    }

    // ---- Tags ----

    [Fact]
    public async Task Tags_are_cleaned_saved_and_shown_on_the_published_article()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var tag = UniqueTag();
        var id = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), [$" {tag.ToUpperInvariant()} ", tag, "new-hire"]);

        var published = await (await factory.ClientFor(Requester)).GetFromJsonAsync<Published>($"/api/kb/articles/{id}");

        published!.Tags.Should().Equal(tag, "new-hire");
    }

    [Fact]
    public async Task A_bad_tag_is_refused_with_its_code()
    {
        var author = await factory.ClientFor(Agent);

        var response = await author.PostAsJsonAsync("/api/articles", new { title = KnowledgeApi.UniqueTitle(), summary = "S.", body = "B.", tags = BadTags });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString().Should().Be("KNOWLEDGE-0013");
    }

    [Fact]
    public async Task Readers_filter_by_a_tag_and_the_tag_list_counts_published_articles_they_may_see()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var requester = await factory.ClientFor(Requester);
        var tag = UniqueTag();
        var publicOne = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), [tag]);
        var internalOne = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), [tag], visibility: "Internal");
        await CreateArticle(author, KnowledgeApi.UniqueTitle(), [tag]);   // a draft: not on the readers' side

        var byTag = await requester.GetFromJsonAsync<Page>($"/api/kb/articles?tag={tag}");
        var tags = await requester.GetFromJsonAsync<List<TagRow>>("/api/kb/tags");
        var staffTags = await author.GetFromJsonAsync<List<TagRow>>("/api/kb/tags");

        byTag!.Items.Select(a => a.Id).Should().Equal(publicOne);
        tags!.Single(t => t.Tag == tag).Articles.Should().Be(1);
        staffTags!.Single(t => t.Tag == tag).Articles.Should().Be(2);
        internalOne.Should().NotBe(publicOne);
    }

    [Fact]
    public async Task A_tag_is_found_by_the_search_box_too_and_the_staff_list_filters_by_it()
    {
        var author = await factory.ClientFor(Agent);
        var tag = UniqueTag();
        var id = await CreateArticle(author, KnowledgeApi.UniqueTitle(), [tag]);

        var bySearch = await author.GetFromJsonAsync<StaffPage>($"/api/articles?search={tag}");
        var byFilter = await author.GetFromJsonAsync<StaffPage>($"/api/articles?tag={tag}");

        bySearch!.Items.Select(a => a.Id).Should().Equal(id);
        byFilter!.Items.Select(a => a.Id).Should().Equal(id);
    }

    // ---- Votes ----

    [Fact]
    public async Task A_reader_votes_once_and_changing_their_mind_replaces_the_vote()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var requester = await factory.ClientFor(Requester);
        var id = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), []);

        (await Vote(requester, id, helpful: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Vote(requester, id, helpful: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var mine = await requester.GetFromJsonAsync<Published>($"/api/kb/articles/{id}");
        var counts = await author.GetFromJsonAsync<Detail>($"/api/articles/{id}");
        counts!.HelpfulVotes.Should().Be(1);
        counts.UnhelpfulVotes.Should().Be(0);
        mine!.MyVote.Should().BeTrue();

        (await Vote(requester, id, helpful: false)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var changed = await author.GetFromJsonAsync<Detail>($"/api/articles/{id}");
        changed!.HelpfulVotes.Should().Be(0);
        changed.UnhelpfulVotes.Should().Be(1);
    }

    [Fact]
    public async Task Different_people_each_have_a_vote_and_nobody_else_sees_how_a_person_voted()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var id = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), []);
        var one = await factory.ClientFor(await factory.CreateUserAsync("Requester"));
        var two = await factory.ClientFor(await factory.CreateUserAsync("Requester"));

        await Vote(one, id, helpful: true);
        await Vote(two, id, helpful: false);

        (await one.GetFromJsonAsync<Published>($"/api/kb/articles/{id}"))!.MyVote.Should().BeTrue();
        (await two.GetFromJsonAsync<Published>($"/api/kb/articles/{id}"))!.MyVote.Should().BeFalse();
        var counts = await author.GetFromJsonAsync<Detail>($"/api/articles/{id}");
        counts!.HelpfulVotes.Should().Be(1);
        counts.UnhelpfulVotes.Should().Be(1);
    }

    [Fact]
    public async Task A_vote_on_an_article_the_reader_cannot_see_is_404()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var requester = await factory.ClientFor(Requester);
        var internalArticle = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), [], visibility: "Internal");
        var draft = await CreateArticle(author, KnowledgeApi.UniqueTitle(), []);

        (await Vote(requester, internalArticle, helpful: true)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Vote(requester, draft, helpful: true)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Vote(requester, 999_999, helpful: true)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Vote(author, internalArticle, helpful: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // ---- Review dates ----

    private async Task WithReviewMonths(int? months, Func<Task> test)
    {
        var admin = await factory.ClientFor(Admin);
        var before = await admin.GetFromJsonAsync<Settings>("/api/kb/settings");
        (await admin.PutAsJsonAsync("/api/kb/settings", new { reviewAfterMonths = months })).EnsureSuccessStatusCode();
        try
        {
            await test();
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/kb/settings", new { reviewAfterMonths = before!.ReviewAfterMonths })).EnsureSuccessStatusCode();
        }
    }

    private async Task Backdate(long articleId, int months)
    {
        await using var conn = factory.OpenDatabase();
        await conn.ExecuteAsync("UPDATE knowledge.article SET reviewed_utc = now() - make_interval(months => @Months) WHERE id = @Id",
            new { Months = months, Id = articleId });
    }

    [Fact]
    public async Task An_article_is_due_for_review_once_it_is_older_than_the_setting_and_marking_it_reviewed_clears_that()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var id = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), []);
        await Backdate(id, months: 7);

        await WithReviewMonths(6, async () =>
        {
            (await author.GetFromJsonAsync<Detail>($"/api/articles/{id}"))!.ReviewDue.Should().BeTrue();
            var due = await author.GetFromJsonAsync<StaffPage>("/api/articles?reviewDue=true&pageSize=100");
            due!.Items.Select(a => a.Id).Should().Contain(id);

            (await editor.PostAsync($"/api/articles/{id}/review", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

            (await author.GetFromJsonAsync<Detail>($"/api/articles/{id}"))!.ReviewDue.Should().BeFalse();
            var after = await author.GetFromJsonAsync<StaffPage>("/api/articles?reviewDue=true&pageSize=100");
            after!.Items.Select(a => a.Id).Should().NotContain(id);
        });
    }

    [Fact]
    public async Task With_reviews_switched_off_nothing_is_due_however_old()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var id = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), []);
        await Backdate(id, months: 50);

        await WithReviewMonths(null, async () =>
        {
            (await author.GetFromJsonAsync<Detail>($"/api/articles/{id}"))!.ReviewDue.Should().BeFalse();
        });
    }

    [Fact]
    public async Task A_draft_nobody_published_is_never_due()
    {
        var author = await factory.ClientFor(Agent);
        var id = await CreateArticle(author, KnowledgeApi.UniqueTitle(), []);

        await WithReviewMonths(1, async () =>
        {
            var detail = await author.GetFromJsonAsync<Detail>($"/api/articles/{id}");
            detail!.ReviewDue.Should().BeFalse();
            detail.ReviewedUtc.Should().BeNull();
        });
    }

    [Fact]
    public async Task Only_a_kb_editor_or_admin_marks_an_article_reviewed_and_only_an_admin_sets_the_months()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var id = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), []);

        (await author.PostAsync($"/api/articles/{id}/review", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await editor.PutAsJsonAsync("/api/kb/settings", new { reviewAfterMonths = 3 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await factory.ClientFor(Admin)).PutAsJsonAsync("/api/kb/settings", new { reviewAfterMonths = 61 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await editor.PostAsync("/api/articles/999999/review", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
