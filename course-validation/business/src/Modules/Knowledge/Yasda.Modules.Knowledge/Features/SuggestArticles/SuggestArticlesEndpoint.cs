using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Knowledge.Features;

internal static class SuggestArticlesEndpoint
{
    // Anyone signed in: a requester is offered answers before filing a ticket, an agent while working one.
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/kb/suggestions", async ([AsParameters] SuggestArticlesQuery query, SuggestArticlesHandler handler, CancellationToken ct) =>
        {
            var articles = await handler.HandleAsync(query, ct);
            return TypedResults.Ok(articles);
        })
        .RequireAuthorization();
    }
}
