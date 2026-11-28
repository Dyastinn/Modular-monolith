using Dapper;
using FluentValidation;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Knowledge.Features;

internal sealed record SuggestArticlesQuery(string? Text = null);

internal sealed record SuggestedArticleDto(long Id, string Title, string Summary);

internal sealed class SuggestArticlesValidator : AbstractValidator<SuggestArticlesQuery>
{
    public SuggestArticlesValidator()
    {
        RuleFor(x => x.Text).MaximumLength(500);
    }
}

internal sealed class SuggestArticlesHandler(IDbConnectionFactory connections, ICurrentUser currentUser)
{
    private const int HowMany = 5;

    // The published articles that best answer what someone has written so far (a subject, say). Anyone may ask, and the Internal
    // articles are only suggested to staff.
    public async Task<IReadOnlyList<SuggestedArticleDto>> HandleAsync(SuggestArticlesQuery q, CancellationToken ct)
    {
        var publicOnly = !KnowledgeRoles.IsWriter(currentUser.Role);

        await using var conn = connections.Create();
        var rows = await conn.QueryAsync<SuggestedArticleDto>(new CommandDefinition(
            "SELECT * FROM knowledge.suggest_articles(@Query, @PublicOnly, @Limit)",
            new { Query = SearchText.ForAnyWord(q.Text), PublicOnly = publicOnly, Limit = HowMany }, cancellationToken: ct));
        return rows.ToList();
    }
}
