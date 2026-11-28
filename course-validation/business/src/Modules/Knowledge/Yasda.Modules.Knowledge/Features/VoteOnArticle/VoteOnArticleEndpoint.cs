using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Knowledge.Features;

internal sealed record VoteOnArticleRequest(bool Helpful);

internal static class VoteOnArticleEndpoint
{
    // Anyone signed in who can read the article. PUT, because answering again replaces the earlier answer.
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut("/kb/articles/{id:long}/vote", async Task<Results<NoContent, NotFound>> (long id, VoteOnArticleRequest body, VoteOnArticleHandler handler, CancellationToken ct) =>
        {
            var found = await handler.HandleAsync(new VoteOnArticleCommand(id, body.Helpful), ct);
            if (!found) return TypedResults.NotFound();
            return TypedResults.NoContent();
        })
        .RequireAuthorization();
    }
}
