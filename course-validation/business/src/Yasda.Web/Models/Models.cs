using Yasda.Shared.BuildingBlocks;

namespace Yasda.Web.Models;

// The API's JSON shapes, as the browser sees them. The server's own types are internal to each module, so the
// browser app keeps its own copies: the HTTP contract is the only thing the two share.

public sealed record User(long Id, string Email, string FullName, string Role, bool IsDisabled, bool MustChangePassword,
    DateTime? LockedOutUntil, DateTime? LastSignIn)
{
    public string Status => IsDisabled ? "Disabled"
        : LockedOutUntil is not null ? "Locked out"
        : MustChangePassword ? "Temporary password"
        : "Active";
}

public sealed record SignInAttempt(long Id, string Email, long? UserId, string Outcome, string? IpAddress, DateTime OccurredUtc);

public sealed record TicketSummary(long Id, string Subject, string Status, string Priority, long RequesterId, string RequesterName,
    long? AssigneeId, string? AssigneeName, DateTime CreatedUtc, DateTime UpdatedUtc, DateTime? NextDueUtc, DateTime? AtRiskFromUtc, bool? SlaPaused,
    string? TeamName, string? CategoryName);

public sealed record TicketMessage(long Id, long AuthorId, string AuthorName, string Body, bool IsInternal, DateTime CreatedUtc);

public sealed record TicketAttachment(long Id, long AuthorId, string AuthorName, string FileName, string ContentType, long SizeBytes,
    bool IsInternal, DateTime CreatedUtc);

public sealed record TicketDetail(long Id, string Subject, string Status, string Priority, long RequesterId, string RequesterName,
    long? AssigneeId, string? AssigneeName, DateTime CreatedUtc, DateTime UpdatedUtc, DateTime? FirstResponseUtc,
    DateTime? ResolvedUtc, DateTime? ClosedUtc, string? CancelReason, long? CategoryId, string? CategoryName, long? TeamId, string? TeamName,
    TicketSlaFacts? Sla, List<TicketMessage> Messages, List<TicketAttachment> Attachments)
{
    public bool IsBeingWorkedOn => Status is "New" or "Open" or "Pending";
    public bool IsFinished => Status is "Closed" or "Cancelled";
}

// The deadlines Sla worked out for a ticket. Only staff ever receive them.
public sealed record TicketSlaFacts(DateTime ResponseDueUtc, bool? ResponseMet, DateTime ResolveDueUtc, bool? ResolutionMet,
    DateTime? NextDueUtc, DateTime? AtRiskFromUtc, bool Paused);

public sealed record SlaPolicy(string Priority, int RespondMinutes, int ResolveMinutes, DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);

// The organization's calendar: when it is open and when it is closed. Times come as "08:00:00"; a closed day has none.
public sealed record CalendarDay(string DayOfWeek, TimeOnly? Opens, TimeOnly? Closes);

public sealed record CalendarHoliday(DateOnly HolidayDate, string Name);

public sealed record BusinessCalendar(string TimeZoneId, DateTime UpdatedUtc, string UpdatedByName, List<CalendarDay> Days, List<CalendarHoliday> Holidays);

// The automatic rules. A rule with no number is off.
public sealed record AutomationSettings(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays, int? DeleteClosedAfterDays,
    DateTime UpdatedUtc, string UpdatedByName);

public sealed record SuggestedArticle(long Id, string Title, string Summary);

public sealed record AttachmentSettings(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText, DateTime UpdatedUtc, string UpdatedByName);

// The reports' rows, as the API sends them.
public sealed record ComplianceRow(string TeamName, string CategoryName, string Priority, long Tickets, long ResponseMeasured, long ResponseMet,
    long ResolutionMeasured, long ResolutionMet, double? ResponseMetPercent, double? ResolutionMetPercent);

public sealed record TimesRow(string TeamName, string Priority, long Answered, double? ResponseMedian, double? ResponseP90,
    long Resolved, double? ResolveMedian, double? ResolveP90);

public sealed record VolumeRow(DateOnly WeekStart, string TeamName, string CategoryName, long Created, long Resolved, long Backlog);

public sealed record BreachedRow(long Id, string Subject, string TeamName, string CategoryName, string Priority, string Status,
    DateTime CreatedUtc, DateTime ResponseDueUtc, bool ResponseBreached, DateTime ResolveDueUtc, bool ResolveBreached);

public sealed record QualityRow(long Id, string Title, string Visibility, long HelpfulVotes, long UnhelpfulVotes, double? HelpfulPercent,
    DateTime? ReviewedUtc, bool ReviewDue);

public sealed record HolidayPreset(string Code, string Country, int Holidays);

public sealed record HolidaysLoaded(int Added, int AlreadyThere);

public sealed record CategorySlaPolicy(long CategoryId, string Priority, int RespondMinutes, int ResolveMinutes, DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);

public sealed record TeamSummary(long Id, string Name, bool IsActive, string NotifyMode, long MemberCount);

public sealed record TeamMember(long UserId, string FullName, string Role, bool Notify, bool IsDisabled);

public sealed record TeamDetail(long Id, string Name, bool IsActive, string NotifyMode, List<TeamMember> Members);

public sealed record Category(long Id, string Name, long? TeamId, string? TeamName, bool IsActive);

public sealed record StaffMember(long Id, string FullName, string Role);

// The knowledge base's JSON shapes. An article has a working copy (what editors change) and published versions (what readers see).
public sealed record ArticleSummary(long Id, string Title, string Summary, string Status, string Visibility, int CurrentVersion,
    long CreatedById, string CreatedByName, string LastEditedByName, DateTime UpdatedUtc,
    string[] Tags, DateTime? ReviewedUtc, bool ReviewDue);

public sealed record ArticleVersionInfo(int Number, string Title, string Visibility, long PublishedById, string PublishedByName, DateTime PublishedUtc);

public sealed record ArticleEditorInfo(long UserId, string UserName, string AddedByName, DateTime AddedUtc);

public sealed record ArticleHistoryLine(string Action, long ActorId, string ActorName, DateTime AtUtc, string? Note, int? VersionNumber);

// CanEdit and CanManageEditors say what this person may do, so a page shows only the controls that will work.
public sealed record ArticleDetail(long Id, string Title, string Summary, string Body, string Status, string Visibility, int CurrentVersion,
    long CreatedById, string CreatedByName, long LastEditedById, string LastEditedByName, DateTime CreatedUtc, DateTime UpdatedUtc,
    string? RejectionReason, string[] Tags, DateTime? ReviewedUtc, bool ReviewDue, long HelpfulVotes, long UnhelpfulVotes,
    bool CanEdit, bool CanManageEditors,
    List<ArticleVersionInfo> Versions, List<ArticleEditorInfo> Editors, List<ArticleHistoryLine> History);

public sealed record PublishedSummary(long Id, string Title, string Summary, string Visibility, DateTime PublishedUtc, string[] Tags);

public sealed record TagCount(string Tag, long Articles);

public sealed record KnowledgeSettings(int? ReviewAfterMonths, DateTime UpdatedUtc, string UpdatedByName);

public sealed record PublishedArticle(long Id, string Title, string Summary, string Body, string Visibility, int VersionNumber, DateTime PublishedUtc,
    string[] Tags, bool? MyVote);

public sealed record PopularArticle(long Id, string Title, string Summary, long Views);

public static class KnowledgeChoices
{
    public static readonly string[] Statuses = ["Draft", "InReview", "Published", "Archived"];
    public static readonly string[] Visibilities = ["Public", "Internal"];

    // Who writes articles, and who decides on them. The API decides; the screens only hide what someone can't do anyway.
    public static bool IsWriter(string? role) => role is Roles.Agent or Roles.TeamLead or Roles.KbEditor or Roles.Admin;
    public static bool IsEditor(string? role) => role is Roles.KbEditor or Roles.Admin;

    public static string StatusText(string status)
    {
        if (status == "InReview") return "In review";
        return status;
    }

    // One line of the history, in words.
    public static string ActionText(string action)
    {
        switch (action)
        {
            case "Created": return "Started the draft";
            case "Edited": return "Changed the words";
            case "Submitted": return "Asked for a review";
            case "Rejected": return "Sent it back";
            case "Published": return "Published";
            case "Archived": return "Archived";
            case "Restored": return "Restored it as a draft";
            case "EditorAdded": return "Added to the edit list";
            case "EditorRemoved": return "Removed from the edit list";
            case "Reviewed": return "Confirmed the article is still right";
            default: return action;
        }
    }
}

// The choices the API accepts, in the order people think of them.
public static class TicketChoices
{
    public static readonly string[] Priorities = ["Low", "Normal", "High", "Critical"];
    public static readonly string[] Statuses = ["New", "Open", "Pending", "Resolved", "Closed", "Cancelled"];

    // Who works on tickets. The API decides; the screens only hide what someone can't do anyway.
    public static bool IsStaff(string? role) => role is Roles.Agent or Roles.TeamLead or Roles.Admin;
    public static readonly string[] NotifyModes = ["LeadsOnly", "LeadsAndSelected", "Everyone"];

    // How a team's notify mode reads on a screen.
    public static string NotifyText(string mode)
    {
        switch (mode)
        {
            case "LeadsAndSelected": return "Team leads and selected members";
            case "Everyone": return "Everyone in the team";
            default: return "Team leads only";
        }
    }

    public static bool IsLead(string? role) => role is Roles.TeamLead or Roles.Admin;
}
