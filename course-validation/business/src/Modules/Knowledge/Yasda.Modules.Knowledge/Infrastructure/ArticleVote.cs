using Yasda.Modules.Knowledge.Domain;

namespace Yasda.Modules.Knowledge.Infrastructure;

// One reader's answer to "Was this helpful?" for one article. A person has one vote per article and may change it. It has no rules
// of its own, so it lives here and not in the domain; it is written with one atomic statement (see VoteOnArticleHandler).
internal sealed class ArticleVote
{
    public ArticleId ArticleId { get; set; }
    public UserId UserId { get; set; }
    public bool Helpful { get; set; }
    public DateTime VotedUtc { get; set; }
}
