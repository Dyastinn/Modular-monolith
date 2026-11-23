using Dapper;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal sealed record DownloadAttachmentQuery(long TicketId, long AttachmentId);

internal sealed record AttachmentRow(Guid StoredName, string FileName, string ContentType);

internal sealed record AttachmentFile(Stream Content, string FileName, string ContentType);

internal sealed class DownloadAttachmentHandler(IDbConnectionFactory connections, ICurrentUser currentUser, IAttachmentStore store)
{
    // null when there is no such file for this person: someone else's ticket, an internal file, or no file at all.
    public async Task<AttachmentFile?> HandleAsync(DownloadAttachmentQuery q, CancellationToken ct)
    {
        var isStaff = TicketRoles.IsHandler(currentUser.Role);
        long? requesterId = null;
        if (!isStaff) requesterId = currentUser.UserId;

        await using var conn = connections.Create();
        var row = await conn.QuerySingleOrDefaultAsync<AttachmentRow>(new CommandDefinition(
            "SELECT * FROM tickets.get_attachment(@TicketId, @AttachmentId, @RequesterId, @IsStaff)",
            new { q.TicketId, q.AttachmentId, RequesterId = requesterId, IsStaff = isStaff }, cancellationToken: ct));
        if (row is null) return null;

        // The row exists but the file is gone (someone cleaned the folder): treated like no file, not a crash.
        try
        {
            return new AttachmentFile(store.OpenRead(row.StoredName), row.FileName, row.ContentType);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
