using Dapper;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Yasda.Modules.Knowledge.Domain;
using Yasda.Modules.Knowledge.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Knowledge.Features;

internal sealed record KnowledgeSettingsDto(int? ReviewAfterMonths, DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);

internal sealed class GetKnowledgeSettingsHandler(IDbConnectionFactory connections)
{
    public async Task<KnowledgeSettingsDto> HandleAsync(CancellationToken ct)
    {
        await using var conn = connections.Create();
        return await conn.QuerySingleAsync<KnowledgeSettingsDto>(new CommandDefinition("SELECT * FROM knowledge.get_settings()", cancellationToken: ct));
    }
}

internal sealed record ChangeKnowledgeSettingsCommand(int? ReviewAfterMonths);

internal sealed class ChangeKnowledgeSettingsHandler(KnowledgeDbContext db, ActingUser actingUser, TimeProvider time)
{
    public async Task HandleAsync(ChangeKnowledgeSettingsCommand cmd, CancellationToken ct)
    {
        var settings = await db.Settings.SingleAsync(ct);
        var person = await actingUser.PersonAsync(ct);
        settings.Change(cmd.ReviewAfterMonths, person.Id, person.Name, time.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed record ChangeKnowledgeSettingsRequest(int? ReviewAfterMonths);

// A review rule is off (no number) or a number of months from 1 to 60.
internal sealed class ChangeKnowledgeSettingsRequestValidator : AbstractValidator<ChangeKnowledgeSettingsRequest>
{
    public ChangeKnowledgeSettingsRequestValidator()
    {
        RuleFor(x => x.ReviewAfterMonths).InclusiveBetween(1, 60).When(x => x.ReviewAfterMonths is not null);
    }
}

internal static class KnowledgeSettingsEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/kb/settings", async Task<Ok<KnowledgeSettingsDto>> (GetKnowledgeSettingsHandler handler, CancellationToken ct) =>
        {
            return TypedResults.Ok(await handler.HandleAsync(ct));
        })
        .RequireAuthorization(policy => policy.RequireRole(Roles.Admin));

        app.MapPut("/kb/settings", async Task<NoContent> (ChangeKnowledgeSettingsRequest body, ChangeKnowledgeSettingsHandler handler, CancellationToken ct) =>
        {
            await handler.HandleAsync(new ChangeKnowledgeSettingsCommand(body.ReviewAfterMonths), ct);
            return TypedResults.NoContent();
        })
        .RequireAuthorization(policy => policy.RequireRole(Roles.Admin));
    }
}
