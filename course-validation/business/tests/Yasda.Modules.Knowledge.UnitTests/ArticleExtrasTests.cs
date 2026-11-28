using AwesomeAssertions;
using Yasda.Modules.Knowledge.Domain;
using Yasda.Shared.BuildingBlocks;
using static Yasda.Modules.Knowledge.UnitTests.Fixtures;

namespace Yasda.Modules.Knowledge.UnitTests;

// Tags, the review date and the review setting: the knowledge base's extras.
public class ArticleExtrasTests
{
    private static ErrorCode CodeOf(Action act)
    {
        var exception = FluentActions.Invoking(act).Should().Throw<DomainException>().Which;
        return exception.Error;
    }

    // ---- Tags ----

    [Fact]
    public void Tags_are_lowercased_trimmed_and_listed_once()
    {
        var tags = ArticleTags.Clean([" VPN ", "vpn", "New-Hire", "", "  "]);

        tags.Should().Equal("vpn", "new-hire");
    }

    [Fact]
    public void No_tags_is_an_empty_list()
    {
        ArticleTags.Clean(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("two words")]
    [InlineData("semi;colon")]
    [InlineData("quote'")]
    [InlineData("a_b")]
    public void A_tag_with_anything_but_letters_digits_and_hyphens_is_refused(string tag)
    {
        CodeOf(() => ArticleTags.Clean([tag])).Should().Be(KnowledgeErrors.TagInvalid);
    }

    [Fact]
    public void A_tag_may_be_30_characters_and_not_31()
    {
        ArticleTags.Clean([new string('a', 30)]).Should().HaveCount(1);
        CodeOf(() => ArticleTags.Clean([new string('a', 31)])).Should().Be(KnowledgeErrors.TagInvalid);
    }

    [Fact]
    public void An_article_may_have_ten_tags_and_not_eleven()
    {
        var ten = Enumerable.Range(1, 10).Select(i => $"tag{i}");
        var eleven = Enumerable.Range(1, 11).Select(i => $"tag{i}");

        ArticleTags.Clean(ten).Should().HaveCount(10);
        CodeOf(() => ArticleTags.Clean(eleven)).Should().Be(KnowledgeErrors.TooManyTags);
    }

    [Fact]
    public void Tags_are_set_when_the_article_is_created_and_replaced_when_it_is_edited()
    {
        var article = Article.Create("Reset", "Quickly.", "Open the page.", ArticleVisibility.Public, Author, Now, ["vpn", "access"]);
        article.Tags.Should().Equal("vpn", "access");

        article.Edit("Reset", "Quickly.", "Open the page.", ArticleVisibility.Public, Author, Nothing, Now, ["password"]);

        article.Tags.Should().Equal("password");
    }

    [Fact]
    public void A_published_version_keeps_the_tags_it_was_published_with()
    {
        var article = Article.Create("Reset", "Quickly.", "Open the page.", ArticleVisibility.Public, Author, Now, ["vpn"]);
        article.Submit(Author, Nothing, Now);
        article.Publish(Kira, actorIsAdmin: false, Now);

        article.Edit("Reset", "Quickly.", "Open the page.", ArticleVisibility.Public, Author, Nothing, Now, ["changed"]);

        article.Versions.Single().Tags.Should().Equal("vpn");
        article.Tags.Should().Equal("changed");
    }

    // ---- Review date ----

    [Fact]
    public void A_draft_has_no_review_date_and_publishing_sets_it()
    {
        var draft = NewDraft();
        draft.ReviewedUtc.Should().BeNull();

        var published = NewPublished();

        published.ReviewedUtc.Should().Be(Now);
    }

    [Fact]
    public void Marking_an_article_reviewed_sets_the_date_and_is_remembered()
    {
        var article = NewPublished();
        var later = Now.AddMonths(7);

        article.MarkReviewed(Kira, later);

        article.ReviewedUtc.Should().Be(later);
        article.UpdatedUtc.Should().Be(later);
        article.History[^1].Action.Should().Be(ArticleAction.Reviewed);
        article.CurrentVersion.Should().Be(1);
    }

    [Fact]
    public void An_article_nobody_has_published_cannot_be_reviewed()
    {
        CodeOf(() => NewDraft().MarkReviewed(Kira, Now)).Should().Be(KnowledgeErrors.NotAllowedInThisStatus);
    }

    [Fact]
    public void An_archived_article_cannot_be_reviewed()
    {
        var article = NewPublished();
        article.Archive(Kira, Now);

        CodeOf(() => article.MarkReviewed(Kira, Now)).Should().Be(KnowledgeErrors.ArticleArchived);
    }

    // ---- The review setting ----

    [Fact]
    public void Reviews_start_switched_off_and_the_months_can_be_set_and_cleared()
    {
        var settings = KnowledgeSettings.Create(Admin.Id, Admin.Name, Now);
        settings.ReviewAfterMonths.Should().BeNull();

        settings.Change(6, Kira.Id, Kira.Name, Now.AddDays(1));
        settings.ReviewAfterMonths.Should().Be(6);
        settings.UpdatedByName.Should().Be(Kira.Name);

        settings.Change(null, Admin.Id, Admin.Name, Now.AddDays(2));
        settings.ReviewAfterMonths.Should().BeNull();
    }
}
