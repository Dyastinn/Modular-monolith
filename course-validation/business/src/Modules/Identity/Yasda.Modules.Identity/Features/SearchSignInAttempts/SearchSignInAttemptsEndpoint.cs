using Yasda.Shared.BuildingBlocks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Identity.Features;

internal static class SearchSignInAttemptsEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/sign-in-attempts", async ([AsParameters] SearchSignInAttemptsQuery query, SearchSignInAttemptsHandler handler, CancellationToken ct) =>
        {
            var page = await handler.HandleAsync(query, ct);
            return TypedResults.Ok(page);
        })
        .RequireAuthorization(p => p.RequireRole(Roles.Admin));
    }
}