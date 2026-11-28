namespace Yasda.Modules.Tickets.Features;

// The days a report covers, as the two UTC moments the SQL compares with. A person picks calendar days in the company's time zone
// ("1 to 30 November"); the database stores UTC, so the first day's midnight and the midnight after the last day are converted here.
// The end is exclusive: a ticket filed at 23:59 on the last day is in, one filed at midnight after it is out.
internal readonly record struct ReportRange(DateTime FromUtc, DateTime ToUtc)
{
    public static ReportRange Of(DateOnly firstDay, DateOnly lastDay, TimeZoneInfo zone)
    {
        var from = StartOfDay(firstDay, zone);
        var to = StartOfDay(lastDay.AddDays(1), zone);
        return new ReportRange(from, to);
    }

    // Midnight in the zone, as UTC. In a few zones daylight saving starts at midnight, so that midnight doesn't exist that day: the
    // day then starts at the first moment that does, an hour later.
    private static DateTime StartOfDay(DateOnly day, TimeZoneInfo zone)
    {
        var midnight = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(midnight)) midnight = midnight.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(midnight, zone);
    }
}
