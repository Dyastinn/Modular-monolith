using AwesomeAssertions;
using Yasda.Modules.Tickets.Features;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.UnitTests;

// The two small pieces under every report: the days turned into UTC moments, and the CSV file.
public class ReportSupportTests
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    // ---- ReportRange ----

    [Fact]
    public void A_range_runs_from_midnight_of_the_first_day_to_midnight_after_the_last_in_the_company_zone()
    {
        var range = ReportRange.Of(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), Manila);

        // Manila is UTC+8: midnight there is 16:00 the evening before in UTC.
        range.FromUtc.Should().Be(new DateTime(2026, 10, 31, 16, 0, 0, DateTimeKind.Utc));
        range.ToUtc.Should().Be(new DateTime(2026, 11, 30, 16, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void A_one_day_range_is_that_whole_day()
    {
        var range = ReportRange.Of(new DateOnly(2026, 11, 15), new DateOnly(2026, 11, 15), Manila);

        (range.ToUtc - range.FromUtc).Should().Be(TimeSpan.FromHours(24));
    }

    [Fact]
    public void A_ticket_filed_one_minute_before_midnight_is_in_and_one_filed_at_midnight_is_out()
    {
        var range = ReportRange.Of(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), Manila);
        var lastMinute = new DateTime(2026, 11, 1, 15, 59, 0, DateTimeKind.Utc);    // 23:59 in Manila
        var midnight = new DateTime(2026, 11, 1, 16, 0, 0, DateTimeKind.Utc);       // 00:00 the next day in Manila

        (lastMinute >= range.FromUtc && lastMinute < range.ToUtc).Should().BeTrue();
        (midnight >= range.FromUtc && midnight < range.ToUtc).Should().BeFalse();
    }

    [Fact]
    public void A_day_that_changes_the_clock_is_23_or_25_hours_long()
    {
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

        var springForward = ReportRange.Of(new DateOnly(2026, 3, 8), new DateOnly(2026, 3, 8), newYork);
        var fallBack = ReportRange.Of(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), newYork);

        (springForward.ToUtc - springForward.FromUtc).Should().Be(TimeSpan.FromHours(23));
        (fallBack.ToUtc - fallBack.FromUtc).Should().Be(TimeSpan.FromHours(25));
    }

    [Fact]
    public void When_the_clock_skips_midnight_the_day_starts_at_the_first_hour_that_exists()
    {
        // Brazil changed its clocks at midnight until 2018: on 2018-11-04 the clock went from 23:59 straight to 01:00.
        var saoPaulo = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

        var range = ReportRange.Of(new DateOnly(2018, 11, 4), new DateOnly(2018, 11, 4), saoPaulo);

        // 01:00 local (UTC-2 in summer time) is 03:00 UTC.
        range.FromUtc.Should().Be(new DateTime(2018, 11, 4, 3, 0, 0, DateTimeKind.Utc));
    }

    // ---- Csv ----

    [Fact]
    public void A_csv_has_a_header_and_one_line_per_row_ending_in_crlf()
    {
        var csv = Csv.Build(["Team", "Tickets"], [new object?[] { "Service desk", 12L }, new object?[] { "Network", 3L }]);

        csv.Should().Be("Team,Tickets\r\nService desk,12\r\nNetwork,3\r\n");
    }

    [Fact]
    public void A_cell_with_a_comma_a_quote_or_a_line_break_is_quoted()
    {
        var csv = Csv.Build(["Subject"], [new object?[] { "Printer, 3rd floor" }, new object?[] { "He said \"no\"" }, new object?[] { "two\nlines" }]);

        csv.Should().Be("Subject\r\n\"Printer, 3rd floor\"\r\n\"He said \"\"no\"\"\"\r\n\"two\nlines\"\r\n");
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://evil\")", "'=HYPERLINK(\"\"http://evil\"\")")]
    [InlineData("+1+1", "'+1+1")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    public void Text_that_a_spreadsheet_would_run_as_a_formula_is_made_plain(string subject, string written)
    {
        var line = Csv.Build(["Subject"], [new object?[] { subject }]).Split("\r\n")[1];

        line.Trim('"').Should().Be(written);
    }

    [Fact]
    public void Numbers_dates_and_yes_or_no_are_written_the_same_on_every_computer()
    {
        var at = new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc);

        var csv = Csv.Build(["A", "B", "C", "D", "E"], [new object?[] { -5L, 12.5, at, true, null }]);

        csv.Split("\r\n")[1].Should().Be("-5,12.5,2026-11-01T08:30:00Z,yes,");
    }
}
