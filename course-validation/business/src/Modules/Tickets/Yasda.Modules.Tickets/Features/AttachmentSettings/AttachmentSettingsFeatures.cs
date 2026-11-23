using Dapper;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Yasda.Modules.Identity.Contracts;
using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal sealed record AttachmentSettingsDto(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText,
    DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);

internal sealed class GetAttachmentSettingsHandler(IDbConnectionFactory connections)
{
    public async Task<AttachmentSettingsDto> HandleAsync(CancellationToken ct)
    {
        await using var conn = connections.Create();
        return await conn.QuerySingleAsync<AttachmentSettingsDto>(new CommandDefinition("SELECT * FROM tickets.get_attachment_settings()", cancellationToken: ct));
    }
}

internal sealed record ChangeAttachmentSettingsCommand(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText);

internal sealed class ChangeAttachmentSettingsHandler(TicketsDbContext db, ICurrentUser currentUser, IUserDirectory users, TimeProvider time)
{
    public async Task HandleAsync(ChangeAttachmentSettingsCommand cmd, CancellationToken ct)
    {
        var settings = await db.AttachmentSettings.SingleAsync(ct);

        var myName = await users.NameOfAsync(currentUser.UserId, ct) ?? currentUser.Username;
        settings.Change(cmd.MaxSizeMb, cmd.AllowImages, cmd.AllowPdf, cmd.AllowOffice, cmd.AllowText,
            new UserId(currentUser.UserId), myName, time.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed record ChangeAttachmentSettingsRequest(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText);

internal sealed class ChangeAttachmentSettingsRequestValidator : AbstractValidator<ChangeAttachmentSettingsRequest>
{
    public ChangeAttachmentSettingsRequestValidator()
    {
        RuleFor(x => x.MaxSizeMb).InclusiveBetween(AttachmentSettings.SmallestLimitMb, AttachmentSettings.LargestLimitMb);
    }
}

internal static class AttachmentSettingsEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        // Anyone signed in may read the limits: the upload form tells people what is accepted.
        app.MapGet("/attachment-settings", async Task<Ok<AttachmentSettingsDto>> (GetAttachmentSettingsHandler handler, CancellationToken ct) =>
        {
            return TypedResults.Ok(await handler.HandleAsync(ct));
        })
        .RequireAuthorization();

        app.MapPut("/attachment-settings", async Task<NoContent> (ChangeAttachmentSettingsRequest body, ChangeAttachmentSettingsHandler handler, CancellationToken ct) =>
        {
            await handler.HandleAsync(new ChangeAttachmentSettingsCommand(body.MaxSizeMb, body.AllowImages, body.AllowPdf, body.AllowOffice, body.AllowText), ct);
            return TypedResults.NoContent();
        })
        .RequireAuthorization(policy => policy.RequireRole(Roles.Admin));
    }
}
