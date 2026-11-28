using Yasda.Modules.Knowledge.Infrastructure;
using Yasda.Shared.BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace Yasda.Modules.Knowledge.Features;

internal sealed record VoteOnArticleCommand(long ArticleId, bool Helpful);

internal sealed class VoteOnArticleHandler(KnowledgeDbContext db, ICurrentUser currentUser, TimeProvider time)
{
    // false when this reader can't see the article (the same test as the reader's article page), so no vote is kept.
    public async Task<bool> HandleAsync(VoteOnArticleCommand cmd, CancellationToken ct)
    {
        var publicOnly = !KnowledgeRoles.IsWriter(currentUser.Role);
        var now = time.GetUtcNow().UtcDateTime;

        // One statement that checks and counts: a person who votes twice at once still ends with one vote, which the table's key
        // guarantees, and a changed mind replaces the first answer.
        var rows = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO knowledge.article_vote (article_id, user_id, helpful, voted_utc)
            SELECT a.id, {currentUser.UserId}, {cmd.Helpful}, {now}
            FROM knowledge.article a
            JOIN knowledge.article_version v ON v.article_id = a.id AND v.number = a.current_version
            WHERE a.id = {cmd.ArticleId} AND a.status <> 'Archived' AND a.current_version > 0
              AND (NOT {publicOnly} OR v.visibility = 'Public')
            ON CONFLICT (article_id, user_id) DO UPDATE SET helpful = excluded.helpful, voted_utc = excluded.voted_utc
            """, ct);
        return rows > 0;
    }
}
