using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal static class UploadAttachmentEndpoint
{
    // The body is the file itself, sent as application/octet-stream, not a multipart form. A form would make ASP.NET Core demand an
    // antiforgery token, and a web page on another site can post a form to us but cannot send this content type (the browser would
    // first ask the API's permission, and the API gives none). Every other content type is refused, so that stays true.
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/tickets/{id:long}/attachments",
            async Task<Results<Created<CreatedId>, NotFound, StatusCodeHttpResult>> (long id, [AsParameters] UploadAttachmentQuery query,
                HttpRequest request, UploadAttachmentHandler handler, CancellationToken ct) =>
            {
                if (request.ContentType != "application/octet-stream")
                    return TypedResults.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var attachmentId = await handler.HandleAsync(new UploadAttachmentCommand(id, query.FileName, query.IsInternal, request.Body), ct);
                if (attachmentId is null) return TypedResults.NotFound();
                return TypedResults.Created($"/api/tickets/{id}/attachments/{attachmentId}", new CreatedId(attachmentId.Value));
            })
            .RequireAuthorization();
    }
}
