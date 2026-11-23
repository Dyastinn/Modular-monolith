using AwesomeAssertions;
using Yasda.Modules.Tickets.Domain;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.UnitTests;

// The ticket's rules for files and the limits an Admin sets, with no database.
public class AttachmentTests
{
    private static readonly DateTime Now = new(2026, 11, 23, 9, 0, 0, DateTimeKind.Utc);
    private static readonly UserId Requester = new(5), Agent = new(3), OtherAgent = new(8);

    private static Ticket NewTicket() =>
        Ticket.Create(new TicketId(1), "Printer won't print", "It says paper jam.", TicketPriority.Normal, Requester, "Rita Cruz", Now);

    private static TicketAttachment Attach(Ticket ticket, UserId by, bool isInternal = false, bool byIsStaff = false) =>
        ticket.AddAttachment(Guid.NewGuid(), by, "Someone", "screenshot.png", "image/png", 1234, isInternal, byIsStaff, Now.AddMinutes(1));

    private static ErrorCode CodeOf(Action act)
    {
        var exception = FluentActions.Invoking(act).Should().Throw<DomainException>().Which;
        return exception.Error;
    }

    [Fact]
    public void A_file_is_added_to_the_ticket_and_touches_it()
    {
        var ticket = NewTicket();

        var attachment = Attach(ticket, Requester);

        ticket.Attachments.Should().ContainSingle().Which.Should().BeSameAs(attachment);
        ticket.UpdatedUtc.Should().Be(Now.AddMinutes(1));
    }

    [Fact]
    public void A_requester_cannot_add_an_internal_file()
    {
        var ticket = NewTicket();

        CodeOf(() => Attach(ticket, Requester, isInternal: true, byIsStaff: false)).Should().Be(TicketsErrors.RequesterCannotAttachInternally);
    }

    [Fact]
    public void Staff_can_add_an_internal_file()
    {
        var ticket = NewTicket();

        Attach(ticket, Agent, isInternal: true, byIsStaff: true).IsInternal.Should().BeTrue();
    }

    [Fact]
    public void A_ticket_holds_at_most_twenty_files()
    {
        var ticket = NewTicket();
        for (var i = 0; i < Ticket.MaxAttachments; i++)
            Attach(ticket, Requester);

        CodeOf(() => Attach(ticket, Requester)).Should().Be(TicketsErrors.TooManyAttachments);
    }

    [Fact]
    public void A_cancelled_ticket_takes_no_more_files()
    {
        var ticket = NewTicket();
        ticket.Cancel("Duplicate", Now);

        CodeOf(() => Attach(ticket, Requester)).Should().Be(TicketsErrors.TicketFinished);
    }

    [Fact]
    public void The_person_who_added_a_file_can_remove_it()
    {
        var ticket = NewTicket();
        var attachment = Attach(ticket, Requester);

        var storedName = ticket.RemoveAttachment(attachment.Id, Requester, byIsStaff: false, byIsLead: false, Now);

        storedName.Should().Be(attachment.StoredName);
        ticket.Attachments.Should().BeEmpty();
    }

    [Fact]
    public void Someone_else_cannot_remove_it_but_a_team_lead_can()
    {
        var ticket = NewTicket();
        var attachment = Attach(ticket, Requester);

        CodeOf(() => ticket.RemoveAttachment(attachment.Id, OtherAgent, byIsStaff: true, byIsLead: false, Now)).Should().Be(TicketsErrors.CannotRemoveAttachment);
        ticket.RemoveAttachment(attachment.Id, OtherAgent, byIsStaff: true, byIsLead: true, Now).Should().Be(attachment.StoredName);
    }

    [Fact]
    public void A_file_that_is_not_there_is_not_found()
    {
        var ticket = NewTicket();

        ticket.RemoveAttachment(99, Requester, byIsStaff: false, byIsLead: false, Now).Should().BeNull();
    }

    [Fact]
    public void A_requester_cannot_even_find_an_internal_file()
    {
        var ticket = NewTicket();
        var internalFile = Attach(ticket, Agent, isInternal: true, byIsStaff: true);

        ticket.RemoveAttachment(internalFile.Id, Requester, byIsStaff: false, byIsLead: false, Now).Should().BeNull();
        ticket.Attachments.Should().ContainSingle();
    }

    [Theory]
    [InlineData("screenshot.png", "screenshot.png")]
    [InlineData("C:\\Users\\rita\\screenshot.png", "screenshot.png")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("  report\u0007.pdf  ", "report.pdf")]
    public void Only_the_last_part_of_a_file_name_is_kept(string sent, string kept)
    {
        TicketAttachment.CleanName(sent).Should().Be(kept);
    }

    [Fact]
    public void New_settings_allow_ten_megabytes_of_every_kind()
    {
        var settings = AttachmentSettings.Create(new UserId(1), "Admin", Now);

        settings.MaxBytes.Should().Be(10L * 1024 * 1024);
        foreach (var kind in Enum.GetValues<FileKind>())
            settings.Allows(kind).Should().BeTrue();
    }

    [Fact]
    public void Each_kind_can_be_switched_off()
    {
        var settings = AttachmentSettings.Create(new UserId(1), "Admin", Now);

        settings.Change(5, allowImages: true, allowPdf: false, allowOffice: false, allowText: true, new UserId(1), "Admin", Now);

        settings.Allows(FileKind.Image).Should().BeTrue();
        settings.Allows(FileKind.Pdf).Should().BeFalse();
        settings.Allows(FileKind.Office).Should().BeFalse();
        settings.Allows(FileKind.Text).Should().BeTrue();
        settings.MaxBytes.Should().Be(5L * 1024 * 1024);
    }
}
