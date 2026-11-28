using AwesomeAssertions;
using Yasda.Modules.Knowledge.Features;

namespace Yasda.Modules.Knowledge.UnitTests;

// An article body is HTML that readers' browsers draw, so the cleaner keeps a short list of formatting and nothing else.
public class ArticleHtmlTests
{
    [Fact]
    public void Plain_formatting_is_kept_as_it_is()
    {
        var html = "<h2>Steps</h2><p>Open <strong>Settings</strong>, then <em>Network</em>.</p><ul><li>one</li><li>two</li></ul><ol><li>first</li></ol><blockquote>Careful.</blockquote>";

        ArticleHtml.Clean(html).Should().Be(html);
    }

    [Fact]
    public void A_script_is_removed_with_what_it_holds()
    {
        ArticleHtml.Clean("<p>Hello</p><script>alert(1)</script>").Should().Be("<p>Hello</p>");
    }

    [Fact]
    public void An_event_handler_on_a_tag_is_removed_and_the_tag_stays()
    {
        ArticleHtml.Clean("<p onclick=\"alert(1)\">Hello</p>").Should().Be("<p>Hello</p>");
    }

    [Fact]
    public void An_image_with_an_error_handler_is_removed()
    {
        ArticleHtml.Clean("<p>Hi</p><img src=\"x\" onerror=\"alert(1)\">").Should().Be("<p>Hi</p>");
    }

    [Fact]
    public void A_frame_and_a_form_are_removed()
    {
        var cleaned = ArticleHtml.Clean("<p>Hi</p><iframe src=\"https://example.com\"></iframe><form action=\"/x\"><input></form>");

        cleaned.Should().NotContain("iframe").And.NotContain("form").And.NotContain("input");
    }

    [Fact]
    public void Style_and_class_are_removed_because_the_page_forbids_inline_style()
    {
        ArticleHtml.Clean("<p style=\"color:red\" class=\"big\">Hi</p>").Should().Be("<p>Hi</p>");
    }

    [Fact]
    public void A_link_keeps_its_address_and_gets_a_rel_so_it_cannot_reach_back()
    {
        var cleaned = ArticleHtml.Clean("<p><a href=\"https://example.com/help\" target=\"_blank\">Help</a></p>");

        cleaned.Should().Be("<p><a href=\"https://example.com/help\" rel=\"noopener noreferrer\">Help</a></p>");
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("vbscript:msgbox(1)")]
    public void A_link_that_runs_code_loses_its_address(string address)
    {
        var cleaned = ArticleHtml.Clean($"<p><a href=\"{address}\">Click</a></p>");

        cleaned.Should().NotContain("href").And.Contain("Click");
    }

    [Fact]
    public void A_mailto_link_is_allowed()
    {
        ArticleHtml.Clean("<p><a href=\"mailto:help@example.com\">Mail us</a></p>").Should().Contain("href=\"mailto:help@example.com\"");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<p><br></p>")]
    [InlineData("<p></p><p> </p>")]
    [InlineData("<script>alert(1)</script>")]
    public void A_body_with_nothing_to_read_becomes_empty(string html)
    {
        ArticleHtml.Clean(html).Should().BeEmpty();
    }

    [Fact]
    public void Plain_text_stays_plain_text()
    {
        ArticleHtml.Clean("Open the sign-in page. Then wait.").Should().Be("Open the sign-in page. Then wait.");
    }

    [Fact]
    public void A_less_than_sign_in_text_stays_text_and_does_not_open_a_tag()
    {
        ArticleHtml.Clean("<p>Use 5 &lt; 6 in the filter</p>").Should().Be("<p>Use 5 &lt; 6 in the filter</p>");
    }
}
