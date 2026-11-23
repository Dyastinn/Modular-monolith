namespace Yasda.Modules.Tickets.Domain;

// A file on a ticket. The file itself is kept outside the database under StoredName, a generated name that tells nothing about
// the file, so a name sent by a person is never used as a path.
internal sealed class TicketAttachment
{
    public const int FileNameMaxLength = 150;

    private TicketAttachment() { }

    internal TicketAttachment(Guid storedName, UserId authorId, string authorName, string fileName, string contentType, long sizeBytes,
        bool isInternal, DateTime createdUtc)
    {
        StoredName = storedName;
        AuthorId = authorId;
        AuthorName = authorName;
        FileName = fileName;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        IsInternal = isInternal;
        CreatedUtc = createdUtc;
    }

    public long Id { get; private set; }
    public Guid StoredName { get; private set; }
    public UserId AuthorId { get; private set; }
    public string AuthorName { get; private set; } = "";
    public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public long SizeBytes { get; private set; }
    public bool IsInternal { get; private set; }
    public DateTime CreatedUtc { get; private set; }

    // A browser sends the bare name, but other clients may send a whole path. Only the last part is kept, without control characters.
    public static string CleanName(string fileName)
    {
        var lastSlash = fileName.LastIndexOfAny(['/', '\\']);
        var name = fileName[(lastSlash + 1)..];
        var visible = name.Where(c => !char.IsControl(c)).ToArray();
        return new string(visible).Trim();
    }
}
