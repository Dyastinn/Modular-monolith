using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Domain;

// Every business rule Tickets can refuse with. Add new codes at the end; never renumber or reuse one.
internal static class TicketsErrors
{
    public static readonly ErrorCode SubjectRequired = new("TICKETS-0001", "A ticket needs a subject",
        "Write one line saying what the problem is, such as \"Printer on the 3rd floor won't print\".");
    public static readonly ErrorCode SubjectTooLong = new("TICKETS-0002", "The subject is too long",
        "Keep the subject to 200 characters; put the details in the message.");
    public static readonly ErrorCode MessageRequired = new("TICKETS-0003", "The message is empty",
        "Write something before sending.");
    public static readonly ErrorCode MessageTooLong = new("TICKETS-0004", "The message is too long",
        "Keep a message to 10,000 characters. Split a long one into two replies.");
    public static readonly ErrorCode TicketFinished = new("TICKETS-0005", "This ticket is closed",
        "A closed or cancelled ticket can't change any more. File a new ticket and mention this one's number.");
    public static readonly ErrorCode InvalidTransition = new("TICKETS-0006", "The ticket can't move to that status from where it is",
        "Reload to see its current status. The message says which statuses allow this step.");
    public static readonly ErrorCode TakenBySomeoneElse = new("TICKETS-0007", "Someone else already has this ticket",
        "Ask them or your team lead to reassign it if you should take it over.");
    public static readonly ErrorCode RequesterCannotWriteNotes = new("TICKETS-0008", "Only staff can write internal notes",
        "Send a normal reply instead. Internal notes are for agents to talk among themselves.");
    public static readonly ErrorCode ReopenWindowPassed = new("TICKETS-0009", "Too late to reopen this ticket",
        "A resolved ticket can be reopened for 7 days. After that, file a new ticket and mention this one's number.");
    public static readonly ErrorCode CancelReasonRequired = new("TICKETS-0010", "A reason is needed to cancel",
        "Say in a few words why the ticket is cancelled, such as \"duplicate of #1042\" (up to 500 characters).");
    public static readonly ErrorCode AssigneeNotStaff = new("TICKETS-0011", "That person can't be assigned tickets",
        "Choose an active agent, team lead or admin from the list.");
    public static readonly ErrorCode NotInTeam = new("TICKETS-0012", "That person isn't in this ticket's team",
        "Choose someone from the ticket's team, or ask an admin to add them to it. Admins can take any team's ticket.");
    public static readonly ErrorCode UnknownTeam = new("TICKETS-0013", "That team doesn't exist",
        "Choose a team from the list.");
    public static readonly ErrorCode TeamInactive = new("TICKETS-0014", "Tickets can't be routed to an inactive team",
        "Choose an active team, or ask an admin to activate this one. Tickets the team already has stay with it.");
    public static readonly ErrorCode CategoryNameRequired = new("TICKETS-0015", "A category needs a name",
        "Give the category a name of 1 to 100 characters, such as \"Hardware\".");
    public static readonly ErrorCode CategoryNameTaken = new("TICKETS-0016", "A category with that name already exists",
        "Choose another name, or change the existing category.");
    public static readonly ErrorCode CloseBeforeReminder = new("TICKETS-0018", "A ticket can't be cancelled before its reminder",
        "Let the requester be reminded first: set the days before the ticket is cancelled higher than the days before the reminder, or switch one of the two rules off.");
    public static readonly ErrorCode CategoryNotAvailable = new("TICKETS-0017", "That category isn't available",
        "Choose a category from the list, or \"Not sure\" and a team lead will sort it.");
    public static readonly ErrorCode AttachmentEmpty = new("TICKETS-0019", "The file is empty",
        "Choose a file that has something in it.");
    public static readonly ErrorCode AttachmentTooLarge = new("TICKETS-0020", "The file is too large",
        "Choose a smaller file. The limit is on the Attachments screen (an Admin can change it).");
    public static readonly ErrorCode AttachmentTypeNotAllowed = new("TICKETS-0021", "That kind of file isn't accepted",
        "Images (PNG, JPEG, GIF, WebP), PDF, Word, Excel and PowerPoint files, and text files (.txt, .log, .csv) can be attached, unless an Admin has switched a kind off. The file's content has to match its name.");
    public static readonly ErrorCode TooManyAttachments = new("TICKETS-0022", "This ticket has too many files",
        "A ticket holds up to 20 files. Remove one that is no longer needed, or put several files into one document.");
    public static readonly ErrorCode RequesterCannotAttachInternally = new("TICKETS-0023", "Only staff can add an internal file",
        "Add the file as a normal attachment instead. Internal files are for agents to share among themselves.");
    public static readonly ErrorCode CannotRemoveAttachment = new("TICKETS-0024", "You can't remove that file",
        "Only the person who added a file, a team lead or an admin can remove it.");
    public static readonly ErrorCode VirusFound = new("TICKETS-0025", "The file was refused by the virus scanner",
        "The scanner found something harmful in the file. Don't open it; scan the computer it came from.");
    public static readonly ErrorCode ScannerUnavailable = new("TICKETS-0026", "Files can't be checked right now",
        "The virus scanner didn't answer, so no file is accepted until it does. Try again in a few minutes, or tell an admin.");
}

