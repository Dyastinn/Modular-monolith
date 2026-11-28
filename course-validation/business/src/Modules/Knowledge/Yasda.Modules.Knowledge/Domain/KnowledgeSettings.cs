using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Knowledge.Domain;

// How the knowledge base is kept up to date. One row for the whole installation, edited by an Admin.
internal sealed class KnowledgeSettings : AggregateRoot<KnowledgeSettingsId>
{
    public const int SuggestedReviewMonths = 6;

    private KnowledgeSettings() { }

    // An article nobody has confirmed for this many months is flagged for review. null: nothing is ever flagged.
    public int? ReviewAfterMonths { get; private set; }
    public DateTime UpdatedUtc { get; private set; }
    public UserId UpdatedById { get; private set; }
    public string UpdatedByName { get; private set; } = "";

    // The real row is seeded by the migration, with reviews off; Create is how the domain makes one (and how the tests do).
    public static KnowledgeSettings Create(UserId by, string byName, DateTime nowUtc)
    {
        return new KnowledgeSettings
        {
            Id = new KnowledgeSettingsId(1),
            UpdatedUtc = nowUtc,
            UpdatedById = by,
            UpdatedByName = byName,
        };
    }

    // The range of the number is checked where the request comes in.
    public void Change(int? reviewAfterMonths, UserId by, string byName, DateTime nowUtc)
    {
        ReviewAfterMonths = reviewAfterMonths;
        UpdatedUtc = nowUtc;
        UpdatedById = by;
        UpdatedByName = byName;
    }
}
