using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal sealed record RemoveAttachmentCommand(long TicketId, long AttachmentId);

internal sealed class RemoveAttachmentHandler(TicketsDbContext db, ICurrentUser currentUser, IAttachmentStore store, TimeProvider time)
{
    // false when there is no such file for this person.
    public async Task<bool> HandleAsync(RemoveAttachmentCommand cmd, CancellationToken ct)
    {
        var me = new UserId(currentUser.UserId);
        var isStaff = TicketRoles.IsHandler(currentUser.Role);
        var ticket = await db.GetVisibleTicketAsync(cmd.TicketId, me, isStaff, ct);
        if (ticket is null) return false;

        var isLead = TicketRoles.Leads.Contains(currentUser.Role);
        var storedName = ticket.RemoveAttachment(cmd.AttachmentId, me, isStaff, isLead, time.GetUtcNow().UtcDateTime);
        if (storedName is null) return false;

        // The row goes first: if deleting the file fails, what is left is a file nobody points to, which does no harm.
        await db.SaveChangesAsync(ct);
        store.Delete(storedName.Value);
        return true;
    }
}
