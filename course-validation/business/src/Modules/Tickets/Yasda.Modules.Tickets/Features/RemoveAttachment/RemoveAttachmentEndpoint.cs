using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Tickets.Features;

internal static class RemoveAttachmentEndpoint
{
    // Whether this person may remove this file is the ticket's call (the one who added it, a team lead or an admin).
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapDelete("/tickets/{ticketId:long}/attachments/{attachmentId:long}",
            async Task<Results<NoContent, NotFound>> (long ticketId, long attachmentId, RemoveAttachmentHandler handler, CancellationToken ct) =>
            {
                var found = await handler.HandleAsync(new RemoveAttachmentCommand(ticketId, attachmentId), ct);
                if (!found) return TypedResults.NotFound();
                return TypedResults.NoContent();
            })
            .RequireAuthorization();
    }
}
