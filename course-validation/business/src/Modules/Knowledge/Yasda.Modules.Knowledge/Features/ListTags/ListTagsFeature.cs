using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Knowledge.Features;

internal sealed record TagDto(string Tag, long Articles);

internal sealed class ListTagsHandler(IDbConnectionFactory connections, ICurrentUser currentUser)
{
    // The tags on the published articles this reader may see, so a reader is never offered a tag that leads to nothing.
    public async Task<IReadOnlyList<TagDto>> HandleAsync(CancellationToken ct)
    {
        var publicOnly = !KnowledgeRoles.IsWriter(currentUser.Role);

        await using var conn = connections.Create();
        var rows = await conn.QueryAsync<TagDto>(new CommandDefinition(
            "SELECT * FROM knowledge.list_tags(@PublicOnly)", new { PublicOnly = publicOnly }, cancellationToken: ct));
        return rows.ToList();
    }
}

internal static class ListTagsEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/kb/tags", async (ListTagsHandler handler, CancellationToken ct) =>
        {
            return TypedResults.Ok(await handler.HandleAsync(ct));
        })
        .RequireAuthorization();
    }
}
