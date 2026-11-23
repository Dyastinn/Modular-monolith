using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Tickets.Features;

internal static class DownloadAttachmentEndpoint
{
    // Always a download, never shown in the page: fileDownloadName makes the answer "Content-Disposition: attachment; filename*=...", and
    // the host adds "X-Content-Type-Options: nosniff" to every answer, so a browser never guesses a different type.
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/tickets/{ticketId:long}/attachments/{attachmentId:long}",
            async Task<Results<FileStreamHttpResult, NotFound>> (long ticketId, long attachmentId, DownloadAttachmentHandler handler, CancellationToken ct) =>
            {
                var file = await handler.HandleAsync(new DownloadAttachmentQuery(ticketId, attachmentId), ct);
                if (file is null) return TypedResults.NotFound();
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .RequireAuthorization();
    }
}
