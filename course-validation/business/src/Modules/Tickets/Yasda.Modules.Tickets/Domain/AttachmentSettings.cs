using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Domain;

// How big an attachment may be and which kinds of file are accepted. One row for the whole installation, edited by an Admin.
internal sealed class AttachmentSettings : AggregateRoot<AttachmentSettingsId>
{
    public const int SmallestLimitMb = 1;
    public const int LargestLimitMb = 25;
    public const int DefaultLimitMb = 10;

    private AttachmentSettings() { }

    public int MaxSizeMb { get; private set; }
    public bool AllowImages { get; private set; }
    public bool AllowPdf { get; private set; }
    public bool AllowOffice { get; private set; }
    public bool AllowText { get; private set; }

    public DateTime UpdatedUtc { get; private set; }
    public UserId UpdatedById { get; private set; }
    public string UpdatedByName { get; private set; } = "";

    public long MaxBytes => MaxSizeMb * 1024L * 1024L;

    // The real row is seeded by the migration; Create is how the domain makes one (and how the tests do).
    public static AttachmentSettings Create(UserId by, string byName, DateTime nowUtc)
    {
        return new AttachmentSettings
        {
            Id = new AttachmentSettingsId(1),
            MaxSizeMb = DefaultLimitMb,
            AllowImages = true,
            AllowPdf = true,
            AllowOffice = true,
            AllowText = true,
            UpdatedUtc = nowUtc,
            UpdatedById = by,
            UpdatedByName = byName,
        };
    }

    // The range of the limit is checked where the request comes in.
    public void Change(int maxSizeMb, bool allowImages, bool allowPdf, bool allowOffice, bool allowText, UserId by, string byName, DateTime nowUtc)
    {
        MaxSizeMb = maxSizeMb;
        AllowImages = allowImages;
        AllowPdf = allowPdf;
        AllowOffice = allowOffice;
        AllowText = allowText;
        UpdatedUtc = nowUtc;
        UpdatedById = by;
        UpdatedByName = byName;
    }

    public bool Allows(FileKind kind)
    {
        return kind switch
        {
            FileKind.Image => AllowImages,
            FileKind.Pdf => AllowPdf,
            FileKind.Office => AllowOffice,
            _ => AllowText,
        };
    }
}
