using AwesomeAssertions;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.UnitTests;

// The words a person types, turned into the query PostgreSQL's full-text search understands.
public class SearchTextTests
{
    [Fact]
    public void Every_word_becomes_a_prefix_and_all_are_required()
    {
        SearchText.ForTsQuery("pri jam").Should().Be("pri:* & jam:*");
    }

    [Fact]
    public void For_suggestions_any_word_is_enough()
    {
        SearchText.ForAnyWord("printer jam").Should().Be("printer:* | jam:*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("&|!():*<->")]
    public void Nothing_to_search_for_is_null(string? text)
    {
        SearchText.ForTsQuery(text).Should().BeNull();
        SearchText.ForAnyWord(text).Should().BeNull();
    }

    [Theory]
    [InlineData("a:* & (b", "a:* & b:*")]
    [InlineData("can't", "can:* & t:*")]
    [InlineData("'; DROP TABLE x; --", "DROP:* & TABLE:* & x:*")]
    public void Punctuation_never_reaches_the_query(string text, string expected)
    {
        SearchText.ForTsQuery(text).Should().Be(expected);
    }

    [Fact]
    public void Accented_letters_and_digits_stay_in_words()
    {
        SearchText.ForTsQuery("Peña 2nd-floor").Should().Be("Peña:* & 2nd:* & floor:*");
    }

    [Fact]
    public void Only_the_first_ten_words_count_and_long_words_are_cut()
    {
        var many = string.Join(" ", Enumerable.Range(1, 15).Select(i => $"w{i}"));
        var longWord = new string('a', 100);

        SearchText.ForTsQuery(many)!.Split(" & ").Should().HaveCount(10);
        SearchText.ForTsQuery(longWord).Should().Be(new string('a', 40) + ":*");
    }
}
