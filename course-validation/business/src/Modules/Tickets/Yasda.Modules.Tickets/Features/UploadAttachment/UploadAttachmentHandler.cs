using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Yasda.Modules.Identity.Contracts;
using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

// The file's name and whether it is internal come in the address; the file itself is the body of the request.
internal sealed record UploadAttachmentQuery(string FileName, bool IsInternal = false);

internal sealed class UploadAttachmentQueryValidator : AbstractValidator<UploadAttachmentQuery>
{
    public UploadAttachmentQueryValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(TicketAttachment.FileNameMaxLength);
    }
}

internal sealed record UploadAttachmentCommand(long TicketId, string FileName, bool IsInternal, Stream Content);

internal sealed class UploadAttachmentHandler(TicketsDbContext db, ICurrentUser currentUser, IUserDirectory users, IAttachmentStore store,
    IVirusScanner scanner, TimeProvider time)
{
    // The new attachment's id, or null when there is no such ticket for this person.
    public async Task<long?> HandleAsync(UploadAttachmentCommand cmd, CancellationToken ct)
    {
        var me = new UserId(currentUser.UserId);
        var isStaff = TicketRoles.IsHandler(currentUser.Role);
        var ticket = await db.GetVisibleTicketAsync(cmd.TicketId, me, isStaff, ct);
        if (ticket is null) return null;

        var settings = await db.AttachmentSettings.SingleAsync(ct);
        var content = await ReadAsync(cmd.Content, settings.MaxBytes, ct);
        if (content.Length == 0) throw new DomainException(TicketsErrors.AttachmentEmpty);

        var fileName = TicketAttachment.CleanName(cmd.FileName);
        var sniffed = FileSniffer.Identify(content, fileName);
        if (sniffed is null || !settings.Allows(sniffed.Value.Kind))
            throw new DomainException(TicketsErrors.AttachmentTypeNotAllowed);

        var scan = await scanner.ScanAsync(content, ct);
        if (scan == ScanResult.Infected) throw new DomainException(TicketsErrors.VirusFound);
        if (scan == ScanResult.Unavailable) throw new DomainException(TicketsErrors.ScannerUnavailable);

        var myName = await users.NameOfAsync(currentUser.UserId, ct) ?? currentUser.Username;
        var storedName = Guid.NewGuid();
        var attachment = ticket.AddAttachment(storedName, me, myName, fileName, sniffed.Value.ContentType, content.Length,
            cmd.IsInternal, isStaff, time.GetUtcNow().UtcDateTime);

        // The file first, then the row: a crash in between leaves a file nobody points to, never a row pointing at no file.
        await store.SaveAsync(storedName, content, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            store.Delete(storedName);
            throw;
        }
        return attachment.Id;
    }

    // Reads the request's body, and stops as soon as it is bigger than the limit instead of reading all of it.
    private static async Task<byte[]> ReadAsync(Stream body, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await body.ReadAsync(chunk, ct);
            if (read == 0) break;

            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxBytes) throw new DomainException(TicketsErrors.AttachmentTooLarge);
        }
        return buffer.ToArray();
    }
}
