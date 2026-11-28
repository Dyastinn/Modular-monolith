# Lesson 30 — Knowledge Base Extras: Tags, "Was This Helpful?" and Articles That Fall Due

Good day, developer! Our knowledge base has articles that are written, reviewed, published and found. Three things are still missing, and each one is a thing a real help desk learns the hard way. Readers want to browse by topic, not only search: they need **tags**. Writers want to know whether an article does its job: they need a **"Was this helpful?"** answer from the people who read it. And articles go stale: the VPN client changes, and the article that explained the old one now misleads people, so an article that nobody has confirmed for a while must be flagged for a **review**. It takes about three hours. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **Tags** | Up to ten short lowercase words on an article, kept with each published version, filterable, and found by the search box |
| **Votes** | One "yes" or "no" per signed-in person per article, which they may change. Written with one atomic statement |
| **Review dates** | When someone last confirmed an article is still right. Publishing counts. A KbEditor can "Mark as reviewed" without changing a word |
| **A setting** | How many months may pass before an article is flagged. Off until an Admin switches it on |
| **Four endpoints** | Vote, list tags, mark reviewed, read and change the setting |
| **Screens** | Tags and the vote buttons for readers; a tag field, a review button and a "Review due" filter for staff; an Admin page, "Article reviews" |

## Why we build it this way

### The pain: three features that each want a different thing

**Tags** tempt you to make a `Tag` table and a join table, with a tag id on each article. That is the textbook answer, and it costs a lot here: two more tables, a way to rename a tag everywhere, a way to clean up tags nobody uses. Our tags are one to three words that a writer types and a reader clicks. They have no description, no owner, nothing to rename.

**Votes** tempt you to read the old vote, then write the new one. Two taps at once, and a person has two votes.

**Review dates** tempt you to run a nightly job that flips a flag called `IsStale`. A flag that a job maintains goes wrong the moment the job does not run, and it cannot answer "stale by whose rule, if the rule changed yesterday?".

### The fix, three times

- **Tags are an array on the article**, `text[]` in PostgreSQL, and a copy on every published version. No tag table. A list of tags is one `unnest` away, and a filter is `p_tag = ANY(tags)`. The tags go through one small cleaning function in the domain, so every tag in the database is already trimmed, lowercase and made of letters, digits and hyphens.
- **A vote is one row per person and article**, written with a single `INSERT ... ON CONFLICT DO UPDATE`. The table's own key makes a second vote impossible, whatever the timing, and a changed mind is the same statement.
- **"Due for review" is never stored.** We store *when it was last reviewed*, and the read function works out "is that more than N months ago?" at the moment of the read, using the setting as it is right now. Change the setting and every article's flag changes with it, with no job to run.

### Now, let's be honest about the cost here

- **A tag is only a string.** Fixing a typo in "vpm" means editing every article that carries it. For a few hundred articles that is fine. For thousands, you would want a tag table, and you would pay for it then.
- **A published version keeps the tags it was published with.** Readers browse by the *published* version's tags, so an editor adding a tag to a draft changes nothing for readers until the draft is published. That is the same rule as the title and body, and it is why a tag appears in two tables.
- **A vote has no history.** A person's change of mind replaces the old answer. We count what people think now, not what they thought first.
- **Votes are visible to staff only as totals.** Nobody can see how a particular person voted. That is a privacy choice, and the test `Different_people_each_have_a_vote_and_nobody_else_sees_how_a_person_voted` keeps it that way.

## 1. Tags

### The cleaning function

A tag is a short word. Everything that is allowed is decided in one place:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/ArticleTags.cs (new)
namespace Yasda.Modules.Knowledge.Domain;

// An article's tags: short lowercase words that group articles ("vpn", "new-hire") so readers can filter by them.
internal static class ArticleTags
{
    public const int MaxCount = 10;
    public const int MaxLength = 30;

    // What is kept: each tag trimmed and lowercased, empty ones dropped, repeats removed. A tag has letters, digits and hyphens only.
    public static string[] Clean(IEnumerable<string>? tags)
    {
        var cleaned = new List<string>();
        if (tags is null) return [];

        foreach (var tag in tags)
        {
            var text = tag.Trim().ToLowerInvariant();
            if (text.Length == 0) continue;
            if (text.Length > MaxLength || !text.All(IsAllowed))
                throw new Yasda.Shared.BuildingBlocks.DomainException(KnowledgeErrors.TagInvalid, $"\"{tag.Trim()}\" is not a valid tag.");
            if (!cleaned.Contains(text)) cleaned.Add(text);
        }

        if (cleaned.Count > MaxCount) throw new Yasda.Shared.BuildingBlocks.DomainException(KnowledgeErrors.TooManyTags);
        return cleaned.ToArray();
    }

    private static bool IsAllowed(char c)
    {
        return char.IsLetterOrDigit(c) || c == '-';
    }
}
```

Look at what is *not* allowed: spaces, semicolons, quotes, underscores. A tag becomes a word in a URL (`kb?tag=vpn`) and a word in a search. A strict alphabet means nothing a person types as a tag can do anything surprising in either place. And the function is a pure one: nothing but text in and text out, so we can test every edge with no database.

Two new errors, in the same style as the others:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/KnowledgeErrors.cs (added)
    public static readonly ErrorCode TagInvalid = new("KNOWLEDGE-0013", "That is not a valid tag",
        "A tag is one word of up to 30 letters, digits or hyphens, such as \"vpn\" or \"new-hire\". Separate tags with commas.");
    public static readonly ErrorCode TooManyTags = new("KNOWLEDGE-0014", "An article has too many tags",
        "Keep to 10 tags. Choose the words a reader would actually search for.");
```

### The article keeps its tags, and so does each version

Add a `Tags` property to `Article`, and take tags in `Create` and `Edit`. The new parameter is optional (`= null`), so the code that already calls them keeps compiling:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/Article.cs (changed)
// New property, next to the others:
    public string[] Tags { get; private set; } = [];

// Create: before
//     public static Article Create(string title, string summary, string body, ArticleVisibility visibility, Person author, DateTime nowUtc)
// after
    public static Article Create(string title, string summary, string body, ArticleVisibility visibility, Person author, DateTime nowUtc,
        IEnumerable<string>? tags = null)
// and in the object initializer of Create, one more line:
            Tags = ArticleTags.Clean(tags),

// Edit: before
//     public void Edit(string title, string summary, string body, ArticleVisibility visibility, Person actor, ArticleAccess access, DateTime nowUtc)
// after
    public void Edit(string title, string summary, string body, ArticleVisibility visibility, Person actor, ArticleAccess access, DateTime nowUtc,
        IEnumerable<string>? tags = null)
// and in the body of Edit, next to the line that sets Body:
        Tags = ArticleTags.Clean(tags);
```

When an article is published, a copy of its text becomes a version, and the copy must carry the tags too, or the readers' list would have nothing to filter by:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/ArticleVersion.cs (changed)
// Before: internal ArticleVersion(int number, string title, string summary, string body, ArticleVisibility visibility, Person publishedBy, DateTime publishedUtc)
// After:
    internal ArticleVersion(int number, string title, string summary, string body, ArticleVisibility visibility, string[] tags, Person publishedBy, DateTime publishedUtc)
// with, inside the constructor:    Tags = tags;
// and a new property:
    public string[] Tags { get; private set; } = [];
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/Article.cs (changed, in Publish)
// Before: _versions.Add(new ArticleVersion(CurrentVersion, Title, Summary, Body, Visibility, actor, nowUtc));
// After:
        _versions.Add(new ArticleVersion(CurrentVersion, Title, Summary, Body, Visibility, Tags, actor, nowUtc));
```

Why `Clean(tags)` inside `Create` and `Edit`, and not in the handler? Because the rule "tags are clean" belongs to the article. Any code that makes or edits an article, now or later, gets clean tags without remembering to ask.

### The API takes tags

Creating and updating an article takes an optional list of tags. Each of the two request records, handlers and commands gets one more member. The *only* check at the door is a sanity limit on the list's length, so nobody sends a million strings to the cleaning function; the domain's rules (ten tags, thirty characters) are the real ones:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/CreateArticle/CreateArticleEndpoint.cs (changed)
// Before: internal sealed record CreateArticleRequest(string Title, string Summary, string Body, ArticleVisibility Visibility = ArticleVisibility.Public);
// After:
internal sealed record CreateArticleRequest(string Title, string Summary, string Body, ArticleVisibility Visibility = ArticleVisibility.Public,
    string[]? Tags = null);
// in its validator:
        RuleFor(x => x.Tags).Must(t => t is null || t.Length <= 50).WithMessage("Send at most 10 tags.");
// and the call:
            var id = await handler.HandleAsync(new CreateArticleCommand(body.Title, body.Summary, body.Body, body.Visibility, body.Tags), ct);
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/CreateArticle/CreateArticleHandler.cs (changed)
internal sealed record CreateArticleCommand(string Title, string Summary, string Body, ArticleVisibility Visibility, string[]? Tags = null);
// and in HandleAsync, the Create call gains the last argument:
        var article = Article.Create(cmd.Title, cmd.Summary, cmd.Body, cmd.Visibility, author, time.GetUtcNow().UtcDateTime, cmd.Tags);
```

The update feature changes in the same three places: `UpdateArticleRequest`, `UpdateArticleCommand`, and the `article.Edit(...)` call, each with `Tags` added at the end, and the same `Must(t => t is null || t.Length <= 50)` rule.

The message says "at most 10" while the check is 50, on purpose. The door only stops absurd input. A person who sends eleven real tags gets the precise error from the domain, `KNOWLEDGE-0014`, with its explanation page.

### Reading `text[]` with Dapper

EF Core, which writes articles, maps a `string[]` to a PostgreSQL `text[]` on its own. Dapper, which reads them, does not. It will hand a record's `string[]` parameter a `text[]` column and fail. Dapper has a hook for this, a **type handler**: a small class that says how to read and write one type. It belongs with the data access, so it goes in Shared.Infrastructure:

```csharp
// src/Shared/Yasda.Shared.Infrastructure/Data/StringArrayTypeHandler.cs (new)
using System.Data;
using Dapper;

namespace Yasda.Shared.Infrastructure;

// PostgreSQL `text[]` columns (an article's tags) arrive as a string[]; this tells Dapper so it can fill a record's string[].
public sealed class StringArrayTypeHandler : SqlMapper.TypeHandler<string[]>
{
    public override void SetValue(IDbDataParameter parameter, string[]? value)
    {
        parameter.Value = value;
    }

    public override string[] Parse(object value)
    {
        return (string[])value;
    }
}
```

Register it once, where Dapper's other type handler is registered (lesson 21 added the one for dates):

```csharp
// src/Shared/Yasda.Shared.Infrastructure/DependencyInjection.cs (added, next to the other AddTypeHandler lines)
        Dapper.SqlMapper.AddTypeHandler(new StringArrayTypeHandler());
```

## 2. Votes

A vote has no rules of its own: it is a yes or a no, it belongs to a person and an article. That means no aggregate, no domain methods, only a row. So it is not part of the domain; it is a plain class in the module's infrastructure:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/ArticleVote.cs (new)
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
```

The handler writes it. This is the interesting part of the lesson:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/VoteOnArticle/VoteOnArticleHandler.cs (new)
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
```

This is the first time we write SQL through EF Core instead of through an entity. **`ExecuteSqlInterpolatedAsync`** runs a statement you give it, and turns every `{value}` in the interpolated string into a *parameter*, not into text pasted in. `{cmd.ArticleId}` is never part of the SQL, it travels beside it, so a person cannot inject anything through it. (Compare it with `ExecuteSqlRaw`, where you build the string yourself and would have to be careful. The "Interpolated" in the name is the safe one.)

Read the statement from the middle out:

- The `SELECT` finds the article *if* this reader may see it: published, not archived, and `Public` unless the caller is staff. The conditions are the readers' rule from lesson 21 again. If the reader may not see it, the `SELECT` returns no row, so the `INSERT` inserts nothing, and the method returns `false`.
- `ON CONFLICT (article_id, user_id) DO UPDATE` is the whole answer to "twice at once". The table's key is `(article_id, user_id)`, so a second insert for the same pair is a *conflict*, and the statement says what to do about it: replace the answer. PostgreSQL resolves two simultaneous votes one after the other, so the second finds the first and updates it. One vote, always.
- `excluded.helpful` is PostgreSQL's name for "the value I was trying to insert".
- The number of rows affected is how we know whether the vote was kept. `0` means the reader could not see the article, and the endpoint answers 404, the same as for any other article they may not read.

Why not load an `ArticleVote`, change it and save? Because between the load and the save, another request can do the same, and two requests would each insert a row, or one would overwrite the other's work. One statement that does the check *and* the write at once leaves nothing in between.

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/VoteOnArticle/VoteOnArticleEndpoint.cs (new)
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Knowledge.Features;

internal sealed record VoteOnArticleRequest(bool Helpful);

internal static class VoteOnArticleEndpoint
{
    // Anyone signed in who can read the article. PUT, because answering again replaces the earlier answer.
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut("/kb/articles/{id:long}/vote", async Task<Results<NoContent, NotFound>> (long id, VoteOnArticleRequest body, VoteOnArticleHandler handler, CancellationToken ct) =>
        {
            var found = await handler.HandleAsync(new VoteOnArticleCommand(id, body.Helpful), ct);
            if (!found) return TypedResults.NotFound();
            return TypedResults.NoContent();
        })
        .RequireAuthorization();
    }
}
```

`PUT` is the right verb: sending the same answer twice has the same effect as sending it once, and sending a different answer replaces it. That is what PUT means.

## 3. Review dates

### The setting

How many months may pass before an article is flagged is a decision an Admin makes, so it is data. One row, like the automatic rules (lesson 26) and the attachment limits (lesson 28). `null` means reviews are off:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/KnowledgeSettings.cs (new)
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
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/Ids.cs (added)
// There is one set of knowledge base settings for the whole installation, so its id is always 1.
internal readonly record struct KnowledgeSettingsId(int Value);
```

### The article remembers when it was last confirmed

`ReviewedUtc` is set when an article is published (publishing is a review: someone just read it and said yes) and when an editor marks it reviewed. It is `null` until the first publish. Add it to `Article`:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/Article.cs (changed)
// New property:
    // When someone last confirmed the published text is still right: set by publishing, and by MarkReviewed. null until it is first
    // published. Whether it is "due" for another look is a setting (how many months), judged when the list is read.
    public DateTime? ReviewedUtc { get; private set; }

// In Publish, after the version is added:
        ReviewedUtc = nowUtc;
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/Article.cs (added, after Publish)
    // An editor confirms the published text is still right, without changing it. Only an article readers can see needs this.
    public void MarkReviewed(Person actor, DateTime nowUtc)
    {
        EnsureNotArchived();
        if (CurrentVersion == 0)
            throw new DomainException(KnowledgeErrors.NotAllowedInThisStatus, $"Can't review article #{Id.Value}: it has never been published.");

        ReviewedUtc = nowUtc;
        UpdatedUtc = nowUtc;
        Record(ArticleAction.Reviewed, actor, nowUtc);
    }
```

`Record(...)` writes a line in the article's history (lesson 20), so "confirmed still right" has a who and a when like every other change. Add the new action to the enum, and to the screen's list of phrases:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Domain/ArticleEnums.cs (changed)
// Before: internal enum ArticleAction { Created, Edited, Submitted, Rejected, Published, Archived, Restored, EditorAdded, EditorRemoved }
// After:
internal enum ArticleAction { Created, Edited, Submitted, Rejected, Published, Archived, Restored, EditorAdded, EditorRemoved, Reviewed }
```

```csharp
// src/Yasda.Web/Models/Models.cs (added, in KnowledgeChoices.ActionText, before the default)
            case "Reviewed": return "Confirmed the article is still right";
```

Marking an article reviewed is a step like submit, publish and archive (lesson 20's `ChangeArticleStatus`), and only a KbEditor or an Admin may do it. So it joins that feature as one more step:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/ChangeArticleStatus/ChangeArticleStatusHandler.cs (changed)
// Before: internal enum ArticleStep { Submit, Reject, Publish, Archive, Restore }
// After:
internal enum ArticleStep { Submit, Reject, Publish, Review, Archive, Restore }
// and in the switch that applies a step, one more case:
            case ArticleStep.Review:
                article.MarkReviewed(person, now);
                break;
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/ChangeArticleStatus/ChangeArticleStatusEndpoint.cs (added, next to the publish endpoint)
        app.MapPost("/articles/{id:long}/review", async Task<Results<NoContent, NotFound>> (long id, ChangeArticleStatusHandler handler, CancellationToken ct) =>
        {
            var found = await handler.HandleAsync(new ChangeArticleStatusCommand(id, ArticleStep.Review), ct);
            return Answer(found);
        })
        .RequireAuthorization(policy => policy.RequireRole(KnowledgeRoles.Editors));
```

### Reading and changing the setting

Same shape as the other settings: a read handler on Dapper, a change handler on the aggregate, a validator, endpoints for Admins only. The number is either missing (off) or between 1 and 60:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/KnowledgeSettings/KnowledgeSettingsFeatures.cs (new)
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
```

`.When(x => x.ReviewAfterMonths is not null)` makes the range rule apply only when there is a number. "Off" is a valid answer.

### The list of tags

Readers are offered tags to click. A tag must never lead nowhere, so the list is built from the *published* articles *this reader may see*, with a count each:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/ListTags/ListTagsFeature.cs (new)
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
```

Register all four new handlers, and the four endpoints, in the module:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/KnowledgeModule.cs (added)
        services.AddScoped<VoteOnArticleHandler>();
        services.AddScoped<ListTagsHandler>();
        services.AddScoped<GetKnowledgeSettingsHandler>();
        services.AddScoped<ChangeKnowledgeSettingsHandler>();
        // ...
        VoteOnArticleEndpoint.Map(knowledge);
        ListTagsEndpoint.Map(knowledge);
        KnowledgeSettingsEndpoints.Map(knowledge);
```

## 4. Storing it

Map the two new tables and the new indexes in `KnowledgeDbContext`. The setting is seeded with reviews off, as with every settings row so far. A vote has a composite key and a foreign key to its article:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/KnowledgeDbContext.cs (added: DbSet, conversion, and two entities in OnModelCreating)
    public DbSet<KnowledgeSettings> Settings => Set<KnowledgeSettings>();
```

```csharp
        c.Properties<KnowledgeSettingsId>().HaveConversion<KnowledgeSettingsIdConverter>();
```

```csharp
        b.Entity<KnowledgeSettings>(e =>
        {
            e.ToTable("settings", t =>
            {
                t.HasCheckConstraint("ck_settings_review_months", "review_after_months IS NULL OR review_after_months BETWEEN 1 AND 60");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.UpdatedByName).HasMaxLength(100);
            e.Property<uint>("RowVersion").IsRowVersion().HasColumnName("xmin");
            e.Ignore(x => x.DomainEvents);
            // Every installation starts with reviews off: nothing is flagged until an Admin says so.
            e.HasData(new
            {
                Id = new KnowledgeSettingsId(1),
                UpdatedUtc = new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc),
                UpdatedById = new UserId(0),
                UpdatedByName = "Installation default",
            });
        });

        b.Entity<ArticleVote>(e =>
        {
            e.ToTable("article_vote");
            // Backstop: a person has one vote per article.
            e.HasKey(x => new { x.ArticleId, x.UserId });
            e.HasOne<Article>().WithMany().HasForeignKey(x => x.ArticleId);
        });
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/KnowledgeDbContext.cs (added, in the article version's mapping, next to its other indexes)
                v.HasIndex(x => x.Tags).HasMethod("gin");
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/KnowledgeDbContext.cs (added, at the bottom of the file)
internal sealed class KnowledgeSettingsIdConverter() : ValueConverter<KnowledgeSettingsId, int>(v => v.Value, v => new KnowledgeSettingsId(v));
```

`e.HasKey(x => new { x.ArticleId, x.UserId })` is the "backstop" the comment speaks of. The `ON CONFLICT` clause in the handler is what *uses* the key; the key is what makes the rule true even if someone later writes a different statement. A rule enforced in one place only is a rule waiting to break.

A **GIN index on `tags`** (the same kind of index as lesson 29's, here on an array) makes `p_tag = ANY(tags)` fast on the version table, which is what the readers' filter searches.

Nothing here needs a hand-written migration yet:

```bash
dotnet ef migrations add AddArticleExtras --project src/Modules/Knowledge/Yasda.Modules.Knowledge --output-dir Infrastructure/Migrations
```

Open the generated file. It adds a `tags` column to `article` and to `article_version`, a `reviewed_utc` column to `article`, and creates `settings` (with its one seeded row) and `article_vote`. For existing articles the new `tags` columns default to an empty array, so nothing breaks.

One thing the generator cannot know. Every article that was published *before* this migration has no review date, and an article with no review date is never "due", so the old articles could never fall due. We say what their date is: when their current version went out. Add one statement to `Up`, after the line that adds `reviewed_utc`:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Migrations/<timestamp>_AddArticleExtras.cs (added in Up, after the AddColumn for reviewed_utc)
            // Articles that were already published count as reviewed when their current version went out. Without a date they could never fall due.
            migrationBuilder.Sql("UPDATE knowledge.article a SET reviewed_utc = v.published_utc FROM knowledge.article_version v WHERE v.article_id = a.id AND v.number = a.current_version;");
```

(The reference build, whose migrations are squashed into one for a database that has no articles yet, has no such line: there is nothing to update.)

## 5. Reading it: the SQL

Now the read side. Four of last lesson's functions change, three are new, and the full-text vector learns about tags. Let's take them in order of dependency.

### The vector learns about tags

Last lesson, `article_vector` had three arguments. A tag should count as much as a title word (a person who types "vpn" wants the VPN articles first), so it gets a fourth argument, with weight `A`. It is a different signature, which PostgreSQL treats as a different function, and the indexes are built on the old one. So the new file drops the indexes, makes the new function, rebuilds the indexes, and then drops the old function:

```sql
-- src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Sql/Functions/knowledge.search_text.v2.sql
-- Full-text search pieces for articles (see tickets.search_text for why the wrappers exist). A word in the title or a tag counts
-- most, then the summary, then the body: ts_rank uses those weights to put the best match first. 'simple' means no stemming; "pri:*" finds "printer".
DROP INDEX IF EXISTS knowledge.ix_article_version_search;
DROP INDEX IF EXISTS knowledge.ix_article_search;

CREATE OR REPLACE FUNCTION knowledge.article_vector(p_title text, p_summary text, p_body text, p_tags text[])
RETURNS tsvector
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_title, ''))), 'A')
        || setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, array_to_string(p_tags, ' '))), 'A')
        || setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_summary, ''))), 'B')
        || setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_body, ''))), 'C');
$$;

CREATE INDEX ix_article_search ON knowledge.article USING gin (knowledge.article_vector(title, summary, body, tags));
CREATE INDEX ix_article_version_search ON knowledge.article_version USING gin (knowledge.article_vector(title, summary, body, tags));

DROP FUNCTION knowledge.article_vector(text, text, text);
```

`array_to_string(p_tags, ' ')` turns `{vpn,new-hire}` into the text `vpn new-hire`, so the tags become words like any others. A tag with a hyphen becomes the two words `new` and `hire` in the vector, and a search for `new-hire` (rebuilt by `SearchText` as `new:* & hire:*`) finds it.

### Settings, the due rule, and the tag list

Three small functions, in one file:

```sql
-- src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Sql/Functions/knowledge.get_settings.v1.sql
-- The knowledge base settings and who changed them last. There is one row.
CREATE OR REPLACE FUNCTION knowledge.get_settings()
RETURNS TABLE (review_after_months integer, updated_utc timestamptz, updated_by_id bigint, updated_by_name text)
LANGUAGE sql STABLE
AS $$
    SELECT s.review_after_months, s.updated_utc, s.updated_by_id, s.updated_by_name::text
    FROM knowledge.settings s
    ORDER BY s.id
    LIMIT 1;
$$;

-- Is an article due for another look at p_now? It is when it was last reviewed more than the set number of months ago. false when
-- it has never been published (no review date) or when reviews are off.
CREATE OR REPLACE FUNCTION knowledge.review_due(p_reviewed_utc timestamptz, p_now timestamptz)
RETURNS boolean
LANGUAGE sql STABLE
AS $$
    SELECT coalesce((SELECT p_reviewed_utc + make_interval(months => s.review_after_months) <= p_now
                     FROM knowledge.settings s ORDER BY s.id LIMIT 1), false);
$$;

-- The tags on published articles this reader may see, with how many articles carry each.
CREATE OR REPLACE FUNCTION knowledge.list_tags(p_public_only boolean)
RETURNS TABLE (tag text, articles bigint)
LANGUAGE sql STABLE
AS $$
    SELECT t.tag::text, COUNT(*)
    FROM knowledge.article a
    JOIN knowledge.article_version v ON v.article_id = a.id AND v.number = a.current_version
    CROSS JOIN LATERAL unnest(v.tags) AS t(tag)
    WHERE a.status <> 'Archived' AND a.current_version > 0
      AND (NOT p_public_only OR v.visibility = 'Public')
    GROUP BY t.tag
    ORDER BY t.tag;
$$;
```

`review_due` is the whole idea of "judged at read time" in four lines. It reads the setting *now*, adds that many months to the date the article was last reviewed, and asks whether the result has passed. Two things make it return `false` instead of `NULL`, which would be confusing in a boolean column: when reviews are off, `review_after_months` is `NULL`, so the sum is `NULL`; and when an article was never reviewed, `p_reviewed_utc` is `NULL`. `coalesce(..., false)` turns both into "not due". It takes `p_now` as an argument instead of calling `now()` so the application's clock (the one tests can move) is the one that counts, as in every lesson since 14.

`unnest(v.tags)` turns an array into one row per element, and `CROSS JOIN LATERAL` lets that happen once per article. Then `GROUP BY t.tag` counts how many articles carry each tag. The WHERE is the readers' rule once more, so a requester is never offered the tag of an Internal article.

### The four functions that change

Each follows last lesson's pattern: copy the file to its next version, change the lines below, and keep the rest.

**The staff list** (`knowledge.search_articles.v2.sql` becomes `v3`, `search_articles` and `count_articles`). It gains a tag filter, a "review due" filter, and the clock to judge it by, and it returns the three new columns:

```sql
-- knowledge.search_articles.v3.sql, in both functions' parameter lists
-- Before: p_query text, p_status text, p_visibility text, p_mine bigint,
-- After:  p_query text, p_status text, p_visibility text, p_mine bigint, p_tag text, p_review_due boolean, p_now timestamptz,
-- (count_articles takes the same three, after p_mine.)

-- search_articles' RETURNS TABLE: add at the end
--               tags text[], reviewed_utc timestamptz, review_due boolean)
-- and its SELECT: add at the end
--           a.tags, a.reviewed_utc, knowledge.review_due(a.reviewed_utc, p_now)

-- the WHERE, in both functions:
-- Before: WHERE (p_query IS NULL OR knowledge.article_vector(a.title, a.summary, a.body) @@ knowledge.search_query(p_query))
-- After:
    WHERE (p_query IS NULL OR knowledge.article_vector(a.title, a.summary, a.body, a.tags) @@ knowledge.search_query(p_query))
      AND (p_tag IS NULL OR p_tag = ANY(a.tags))
      AND (NOT p_review_due OR knowledge.review_due(a.reviewed_utc, p_now))
```

**The readers' list** (`knowledge.search_published_articles.v3.sql`). A tag filter, the tags in each row, and the vector with four arguments. A reader filters by the *published version's* tags (`v.tags`), not the working copy's:

```sql
-- knowledge.search_published_articles.v3.sql
-- search_published_articles: Before: p_query text, p_public_only boolean, p_sort text, ...
--                            After:  p_query text, p_public_only boolean, p_tag text, p_sort text, ...
--   RETURNS TABLE: add   tags text[]      SELECT: add   v.tags
-- count_published_articles:  Before: (p_query text, p_public_only boolean)   After: (p_query text, p_public_only boolean, p_tag text)
-- the WHERE, in both functions:
-- Before: AND (p_query IS NULL OR knowledge.article_vector(v.title, v.summary, v.body) @@ knowledge.search_query(p_query))
-- After:
      AND (p_tag IS NULL OR p_tag = ANY(v.tags))
      AND (p_query IS NULL OR knowledge.article_vector(v.title, v.summary, v.body, v.tags) @@ knowledge.search_query(p_query))
```

**One article for staff** (`knowledge.get_article.v2.sql`). It needs the clock for `review_due`, and returns the tags, the review facts, and the vote totals:

```sql
-- knowledge.get_article.v2.sql
-- Before: CREATE OR REPLACE FUNCTION knowledge.get_article(p_id bigint)
-- After:  CREATE OR REPLACE FUNCTION knowledge.get_article(p_id bigint, p_now timestamptz)
-- RETURNS TABLE: Before: ... created_utc timestamptz, updated_utc timestamptz, rejection_reason text)
--                After:  ... created_utc timestamptz, updated_utc timestamptz, rejection_reason text,
--                              tags text[], reviewed_utc timestamptz, review_due boolean, helpful_votes bigint, unhelpful_votes bigint)
-- SELECT: Before: ... a.created_utc, a.updated_utc, a.rejection_reason::text
--         After:  ... a.created_utc, a.updated_utc, a.rejection_reason::text,
           a.tags, a.reviewed_utc, knowledge.review_due(a.reviewed_utc, p_now),
           (SELECT COUNT(*) FROM knowledge.article_vote x WHERE x.article_id = a.id AND x.helpful),
           (SELECT COUNT(*) FROM knowledge.article_vote x WHERE x.article_id = a.id AND NOT x.helpful)
```

The two sub-selects count votes; they return totals and never a person.

**One article for readers** (`knowledge.get_published_article.v2.sql`). It takes the person's id so it can say what *they* answered:

```sql
-- knowledge.get_published_article.v2.sql
-- Before: (p_id bigint, p_public_only boolean)        After: (p_id bigint, p_public_only boolean, p_user_id bigint)
-- RETURNS TABLE: add at the end   tags text[], my_vote boolean
-- SELECT: add at the end   v.tags,
           (SELECT x.helpful FROM knowledge.article_vote x WHERE x.article_id = a.id AND x.user_id = p_user_id)
```

`my_vote` is `true`, `false`, or `NULL` when the person has not answered. `NULL` is not "no", and the screen tells them apart.

**Suggestions** (`knowledge.suggest_articles.v2.sql`). Same arguments, so `CREATE OR REPLACE` is allowed: only the vector calls change, to use tags:

```sql
-- knowledge.suggest_articles.v2.sql
-- Before: knowledge.article_vector(v.title, v.summary, v.body)       (in the WHERE and in the ts_rank)
-- After:  knowledge.article_vector(v.title, v.summary, v.body, v.tags)
```

### The migration

```bash
dotnet ef migrations add AddArticleExtrasFunctions --project src/Modules/Knowledge/Yasda.Modules.Knowledge --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Migrations/<timestamp>_AddArticleExtrasFunctions.cs (the file EF Core made; replace its content)
using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Knowledge.Infrastructure.Migrations
{
    // The read-side functions for tags, votes and reviews. The model did not change, so this migration is all hand-written SQL.
    public partial class AddArticleExtrasFunctions : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddArticleExtrasFunctions).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("knowledge.search_text.v2.sql"));

            // The arguments of these four change, so each old one is dropped before the new one is made.
            migrationBuilder.Sql("DROP FUNCTION knowledge.get_published_article(bigint, boolean);");
            migrationBuilder.Sql("DROP FUNCTION knowledge.get_article(bigint);");
            migrationBuilder.Sql("DROP FUNCTION knowledge.count_published_articles(text, boolean);");
            migrationBuilder.Sql("DROP FUNCTION knowledge.search_published_articles(text, boolean, text, boolean, integer, integer);");
            migrationBuilder.Sql("DROP FUNCTION knowledge.count_articles(text, text, text, bigint);");
            migrationBuilder.Sql("DROP FUNCTION knowledge.search_articles(text, text, text, bigint, text, boolean, integer, integer);");

            migrationBuilder.Sql(Sql("knowledge.get_settings.v1.sql"));
            migrationBuilder.Sql(Sql("knowledge.search_articles.v3.sql"));
            migrationBuilder.Sql(Sql("knowledge.get_article.v2.sql"));
            migrationBuilder.Sql(Sql("knowledge.search_published_articles.v3.sql"));
            migrationBuilder.Sql(Sql("knowledge.get_published_article.v2.sql"));
            migrationBuilder.Sql(Sql("knowledge.suggest_articles.v2.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.list_tags(boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.review_due(timestamptz, timestamptz);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.get_settings();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.get_published_article(bigint, boolean, bigint);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.count_published_articles(text, boolean, text);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.search_published_articles(text, boolean, text, text, boolean, integer, integer);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.get_article(bigint, timestamptz);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.count_articles(text, text, text, bigint, text, boolean, timestamptz);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.search_articles(text, text, text, bigint, text, boolean, timestamptz, text, boolean, integer, integer);");
            migrationBuilder.Sql("DROP INDEX IF EXISTS knowledge.ix_article_version_search;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS knowledge.ix_article_search;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.article_vector(text, text, text, text[]);");

            migrationBuilder.Sql(Sql("knowledge.search_text.v1.sql"));
            migrationBuilder.Sql(Sql("knowledge.get_article.v1.sql"));
            migrationBuilder.Sql(Sql("knowledge.get_published_article.v1.sql"));
            migrationBuilder.Sql(Sql("knowledge.search_articles.v2.sql"));
            migrationBuilder.Sql(Sql("knowledge.search_published_articles.v2.sql"));
            migrationBuilder.Sql(Sql("knowledge.suggest_articles.v1.sql"));
        }
    }
}
```

Notice that `list_tags` and `review_due` have no line of their own in `Up`: they live in `knowledge.get_settings.v1.sql` beside `get_settings`, so that one `Sql(...)` call creates all three, and `Down` drops all three by name.

In the reference build, which squashes each module's migrations, these edits are in the `v1` files and one `AddReadFunctions`. Your history is longer, and the database is the same.

### The handlers pass what the functions now ask for

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/GetArticle/GetArticleHandler.cs (changed)
// The handler takes the clock, and the function the time:
internal sealed class GetArticleHandler(IDbConnectionFactory connections, ActingUser actingUser, TimeProvider time)
// ...
            SELECT * FROM knowledge.get_article(@ArticleId, @Now);
// ...
            """, new { q.ArticleId, Now = time.GetUtcNow().UtcDateTime }, cancellationToken: ct));
// ArticleDetailDto gains, just before CanEdit, and the row type (ArticleRow) gains at its end:
//     string[] Tags, DateTime? ReviewedUtc, bool ReviewDue, long HelpfulVotes, long UnhelpfulVotes,
// and the final `new ArticleDetailDto(...)` passes row.Tags, row.ReviewedUtc, row.ReviewDue, row.HelpfulVotes, row.UnhelpfulVotes before canEdit.
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/GetPublishedArticle/GetPublishedArticleHandler.cs (changed)
internal sealed record PublishedArticleDto(long Id, string Title, string Summary, string Body, string Visibility, int VersionNumber, DateTime PublishedUtc,
    string[] Tags, bool? MyVote);
// ...
            "SELECT * FROM knowledge.get_published_article(@ArticleId, @PublicOnly, @UserId)",
            new { q.ArticleId, PublicOnly = publicOnly, UserId = currentUser.UserId }, cancellationToken: ct));
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/BrowsePublishedArticles/BrowsePublishedArticlesHandler.cs (changed)
// Add at the top: using Yasda.Modules.Knowledge.Domain;   (for ArticleTags)
internal sealed record BrowsePublishedArticlesQuery(string? Search = null, string? Tag = null, string? Sort = null, bool Desc = false, int Page = 1, int PageSize = 20);
internal sealed record PublishedArticleRowDto(long Id, string Title, string Summary, string Visibility, DateTime PublishedUtc, string[] Tags);
// in the validator:
        RuleFor(x => x.Tag).MaximumLength(ArticleTags.MaxLength);
// and the SQL calls:
            SELECT * FROM knowledge.search_published_articles(@Query, @PublicOnly, @Tag, @Sort, @Desc, @Page, @PageSize);
            SELECT knowledge.count_published_articles(@Query, @PublicOnly, @Tag);
            """, new { Query = SearchText.ForTsQuery(q.Search), PublicOnly = publicOnly, q.Tag, q.Sort, q.Desc, q.Page, q.PageSize }, cancellationToken: ct));
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/SearchArticles/SearchArticlesHandler.cs (changed)
// Add at the top: using Yasda.Modules.Knowledge.Domain;   (for ArticleTags)
// The query gains the filters, and the row the three new columns:
    string? Tag = null, bool ReviewDue = false, string? Sort = null, bool Desc = false, int Page = 1, int PageSize = 20);
    // ... DateTime UpdatedUtc, string[] Tags, DateTime? ReviewedUtc, bool ReviewDue);
// The handler takes the clock: SearchArticlesHandler(IDbConnectionFactory connections, ICurrentUser currentUser, TimeProvider time)
        var args = new { Query = SearchText.ForTsQuery(q.Search), q.Status, q.Visibility, Mine = mine, q.Tag, q.ReviewDue, Now = time.GetUtcNow().UtcDateTime, q.Sort, q.Desc, q.Page, q.PageSize };
            SELECT * FROM knowledge.search_articles(@Query, @Status, @Visibility, @Mine, @Tag, @ReviewDue, @Now, @Sort, @Desc, @Page, @PageSize);
            SELECT knowledge.count_articles(@Query, @Status, @Visibility, @Mine, @Tag, @ReviewDue, @Now);
```

One last place: the seed. A fresh development database should show tags, so the three sample articles from lesson 20 are given some. In `KnowledgeDatabase.cs`, each `Article.Create(...)` gets a last argument: `["password", "access"]`, `["network"]` and `["vpn"]`.

Run the build, and then the tests:

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
```

The tests that failed to compile (anything calling `ArticleVersion`'s constructor, `GetArticle`'s functions) are the ones to fix with the new arguments, and the compiler lists each one.

## 6. The screens

### The models

```csharp
// src/Yasda.Web/Models/Models.cs (changed)
// ArticleSummary gains at the end:    string[] Tags, DateTime? ReviewedUtc, bool ReviewDue
// ArticleDetail gains, before CanEdit:   string[] Tags, DateTime? ReviewedUtc, bool ReviewDue, long HelpfulVotes, long UnhelpfulVotes,
// PublishedSummary gains at the end:  string[] Tags
// PublishedArticle gains at the end:  string[] Tags, bool? MyVote

public sealed record TagCount(string Tag, long Articles);

public sealed record KnowledgeSettings(int? ReviewAfterMonths, DateTime UpdatedUtc, string UpdatedByName);
```

### Readers: tags, and the vote

On the knowledge base's front page (`Kb.razor`), a row of tags above the list, a "Showing" line that says what filters are on, and each article's tags under its summary. The tag is a link whose address carries `?tag=`, which is how every list in this course keeps its state (lesson 08):

```razor
@* src/Yasda.Web/Pages/Knowledge/Kb.razor (added, before the list) *@
@if (_tags.Count > 0)
{
    <nav class="tag-row" aria-label="Tags">
        <span>Tags:</span>
        <ul class="tag-list">
            @foreach (var tag in _tags)
            {
                <li><a href="@Url.With("kb", ("tag", tag.Tag))">@tag.Tag (@tag.Articles)</a></li>
            }
        </ul>
    </nav>
}

@if (!string.IsNullOrWhiteSpace(Search) || !string.IsNullOrEmpty(Tag))
{
    <p>Showing: @ShowingText(). <a href="kb">Clear filters</a></p>
}
```

```csharp
// src/Yasda.Web/Pages/Knowledge/Kb.razor (added, in @code)
    [SupplyParameterFromQuery] public string? Tag { get; set; }
    private List<TagCount> _tags = [];

    private string ShowingText()
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(Tag)) parts.Add($"tagged \"{Tag}\"");
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"matching \"{Search}\"");
        return string.Join(", ", parts);
    }

    private static string TagsText(PublishedSummary article)
    {
        if (article.Tags.Length == 0) return "";
        return " Tags: " + string.Join(", ", article.Tags) + ".";
    }

// and where the page loads (OnParametersSetAsync):
        _result = await Api.Get<PagedResult<PublishedSummary>>(Url.With("api/kb/articles", ("search", Search), ("tag", Tag), ("page", PageNumber), ("pageSize", PageSize)));
        var tags = await Api.Get<List<TagCount>>("api/kb/tags");
        if (tags is not null) _tags = tags;
```

The tags sit in a list so each one is its own item, and a little CSS puts space between them. (A first version separated them with a space written in the Razor, and Razor drops a space that stands alone, so the links ran together.)

```css
/* src/Yasda.Web/wwwroot/css/app.css (add anywhere, for example before .hint) */
/* A row of tags: the label, then the tags side by side with space between them. */
.tag-row {
    display: flex;
    flex-wrap: wrap;
    gap: 0 var(--gap-s);
    margin: var(--gap-m) 0;
}

.tag-list {
    display: flex;
    flex-wrap: wrap;
    gap: 0 var(--gap-m);
    list-style: none;
    margin: 0;
    padding: 0;
}
```

In the article's list line, add `@TagsText(article)` after the "Updated" time. And `KbArticle.razor`, the page a reader reads, shows the tags as links, and ends with the question:

```razor
@* src/Yasda.Web/Pages/Knowledge/KbArticle.razor (added) *@
    @if (_article.Tags.Length > 0)
    {
        <div class="tag-row">
            <span>Tags:</span>
            <ul class="tag-list">
                @foreach (var tag in _article.Tags)
                {
                    <li><a href="@Url.With("kb", ("tag", tag))">@tag</a></li>
                }
            </ul>
        </div>
    }

    <section aria-labelledby="helpful">
        <h2 id="helpful">Was this helpful?</h2>
        <div class="actions">
            <button type="button" @onclick="() => Vote(true)" disabled="@Api.Busy">Yes, it helped</button>
            <button type="button" @onclick="() => Vote(false)" disabled="@Api.Busy">No, it didn't</button>
        </div>
        @if (_article.MyVote is not null)
        {
            <p class="muted">You answered: @(_article.MyVote == true ? "it helped" : "it didn't help"). You can change your answer.</p>
        }
    </section>
```

```csharp
// src/Yasda.Web/Pages/Knowledge/KbArticle.razor (changed, in @code: loading moves into a method so a vote can reload the page)
    protected override async Task OnParametersSetAsync()
    {
        await Load();
    }

    private async Task Load()
    {
        _article = await Api.Get<PublishedArticle>($"api/kb/articles/{Id}");
    }

    private async Task Vote(bool helpful)
    {
        await Api.Put($"api/kb/articles/{Id}/vote", new { helpful }, "Thanks for letting us know.");
        await Load();
    }
```

The message under the buttons is where `MyVote`'s three states pay off: `null` shows nothing, `true` and `false` show what they answered and that they may change it.

### Staff: tags, review buttons and a filter

In `ArticleEdit.razor` (the page where an article is written and where an editor decides on it): a tags field with a hint, a "Due for review" notice and the vote totals on top, and "Mark as reviewed" next to the other editor actions.

```razor
@* src/Yasda.Web/Pages/Knowledge/ArticleEdit.razor (added) *@
@* In the facts line under the title: *@
            · @(_article.Tags.Length == 0 ? "No tags" : "Tags: " + string.Join(", ", _article.Tags))

@* Before the buttons: *@
    @if (_article is not null && _article.ReviewDue)
    {
        <p><strong>Due for review:</strong> nobody has confirmed this article is still right since <TimeAgo Utc="_article.ReviewedUtc!.Value" />.</p>
    }

    @if (_article is not null && _article.CurrentVersion > 0)
    {
        <p>Readers' answers to "Was this helpful?": @_article.HelpfulVotes yes, @_article.UnhelpfulVotes no.
            @if (_article.ReviewedUtc is not null)
            {
                <text> Last confirmed still right <TimeAgo Utc="_article.ReviewedUtc.Value" />.</text>
            }
        </p>
    }

@* Among the editor's buttons: *@
            @if (IsEditor && _article.CurrentVersion > 0 && _article.Status != "Archived")
            {
                <button type="button" @onclick="MarkReviewed" disabled="@Api.Busy">Mark as reviewed</button>
            }

@* In the form, after Body: *@
            <div class="field">
                <label for="tags">Tags</label>
                <InputText id="tags" @bind-Value="_tags" aria-describedby="tags-hint" />
                <span class="hint" id="tags-hint">Separate with commas. Up to 10 words of letters, digits and hyphens, such as vpn, new-hire. Readers can filter by them.</span>
            </div>
```

```csharp
// src/Yasda.Web/Pages/Knowledge/ArticleEdit.razor (changed, in @code)
// The field: private string _title = "", _summary = "", _body = "", _visibility = "Public", _reason = "", _tags = "";
// Load fills it:   _tags = string.Join(", ", _article.Tags);
// Save sends it, in both calls (create and update):   tags = TagArray()

    // The tags field is one line of words separated by commas; the API takes a list.
    private string[] TagArray()
    {
        var tags = new List<string>();
        foreach (var part in _tags.Split(','))
        {
            var tag = part.Trim();
            if (tag.Length > 0) tags.Add(tag);
        }
        return tags.ToArray();
    }

    // The tags as the page would show them after saving, to tell whether the field changed.
    private string TagList()
    {
        return string.Join(", ", TagArray().Select(t => t.ToLowerInvariant()).Distinct());
    }

    private async Task MarkReviewed()
    {
        await Step("review", "Marked as reviewed.");
    }
```

The page's "unsaved changes" check (lesson 11's `NavigationLock`) has to know about tags too, or typing a tag and leaving would not warn: the new-article test becomes `... || _tags.Length > 0`, and the edit-article test adds `|| TagList() != string.Join(", ", _article.Tags)`. `TagList` mirrors what the server will store (lowercase, no repeats), so "VPN" on the screen and "vpn" in the database do not look like a change. After a new article is saved, `_tags = ""` is cleared along with the other fields, so the page does not warn about a form that was just saved.

In `KbManage.razor`, the staff list: a "Tag" field and a checkbox "Only articles due for review" in the filters, `Tag` and `ReviewDue` as query parameters like the others, and a "Last reviewed" column:

```razor
@* src/Yasda.Web/Pages/Knowledge/KbManage.razor (added) *@
@* In the filter form: *@
    <div class="field">
        <label for="tag">Tag</label>
        <InputText id="tag" @bind-Value="_tag" maxlength="30" />
    </div>
    <div class="check">
        <InputCheckbox id="review-due" @bind-Value="_reviewDue" />
        <label for="review-due">Only articles due for review</label>
    </div>

@* In the table: *@
                    <th scope="col">Last reviewed</th>
@* and in each row: *@
                        <td>
                            @if (article.ReviewDue)
                            {
                                <strong>Review due</strong><text>, </text>
                            }
                            @if (article.ReviewedUtc is null)
                            {
                                <text>Never</text>
                            }
                            else
                            {
                                <TimeAgo Utc="article.ReviewedUtc.Value" />
                            }
                        </td>
```

```csharp
// src/Yasda.Web/Pages/Knowledge/KbManage.razor (changed, in @code)
    [SupplyParameterFromQuery] public string? Tag { get; set; }
    [SupplyParameterFromQuery] public bool ReviewDue { get; set; }
// the form's own fields:  private string? _search, _status, _visibility, _tag;   private bool _mine, _reviewDue;
// when the parameters arrive:   _tag = Tag;   _reviewDue = ReviewDue;
// in the summary of active filters:
            if (!string.IsNullOrEmpty(Tag)) parts.Add($"tagged \"{Tag}\"");
            if (ReviewDue) parts.Add("due for review");
// in the address the list loads from, and in the one the form's submit goes to, two more entries each:
//     ("tag", Tag), ("reviewDue", ReviewDue ? true : null)
//     ["tag"] = string.IsNullOrWhiteSpace(_tag) ? null : _tag.Trim().ToLowerInvariant(),
//     ["reviewDue"] = _reviewDue ? "true" : null,
```

The tag is lowercased before the address is built, matching how tags are stored. The filter's label also changes from "Title or summary" to "Search", because search now covers the body and the tags too.

### The Admin page

The setting's own page. A checkbox says whether reviews are on, and only when it is does a number field appear:

```razor
@* src/Yasda.Web/Pages/Admin/KnowledgeReviews.razor (new) *@
@page "/kb/settings"
@attribute [Authorize(Roles = Roles.Admin)]
@inject ApiClient Api

<PageTitle>Article reviews · YASDA</PageTitle>

<PageHeader Title="Article reviews">
    <Description>
        An article can go out of date. Choose how long an article may go without anyone confirming it is still right; after that, the
        list of articles flags it, and a KbEditor reads it again and marks it as reviewed.
    </Description>
</PageHeader>

@if (_settings is null)
{
    <p role="status">Loading…</p>
}
else
{
    <EditForm Model="this" OnSubmit="Save">
        <div class="check">
            <InputCheckbox id="reviews-on" @bind-Value="_on" />
            <label for="reviews-on">Flag articles that have not been reviewed for a while</label>
        </div>
        @if (_on)
        {
            <div class="field">
                <label for="months">Months without a review</label>
                <InputNumber id="months" @bind-Value="_months" min="1" max="60" aria-describedby="months-hint" />
                <span id="months-hint" class="hint">Publishing an article counts as a review. Six months is a good start.</span>
            </div>
        }

        <p class="muted">Last changed by @_settings.UpdatedByName, <TimeAgo Utc="_settings.UpdatedUtc" />.</p>
        <div class="actions">
            <button type="submit" disabled="@Api.Busy">Save</button>
        </div>
    </EditForm>
}

@code {
    private KnowledgeSettings? _settings;
    private bool _on;
    private int _months = 6;

    protected override async Task OnInitializedAsync()
    {
        await Load();
    }

    private async Task Load()
    {
        var settings = await Api.Get<KnowledgeSettings>("api/kb/settings");
        if (settings is null) return;

        _settings = settings;
        _on = settings.ReviewAfterMonths is not null;
        if (settings.ReviewAfterMonths is not null) _months = settings.ReviewAfterMonths.Value;
    }

    // Whether or not it worked, show the setting as it is now: a refused change should not look saved.
    private async Task Save()
    {
        int? months = null;
        if (_on) months = _months;

        await Api.Put("api/kb/settings", new { reviewAfterMonths = months }, "Saved.");
        await Load();
    }
}
```

And a link for Admins in the navigation:

```razor
@* src/Yasda.Web/Layout/NavMenu.razor (added, in the Admin-only part) *@
            <li><NavItem Href="kb/settings">Article reviews</NavItem></li>
```

## How a request flows

```mermaid
sequenceDiagram
    participant R as Reader
    participant S as Article page
    participant A as PUT /api/kb/articles/{id}/vote
    participant H as VoteOnArticleHandler
    participant DB as PostgreSQL
    R->>S: clicks "Yes, it helped"
    S->>A: { "helpful": true }
    A->>H: article id, helpful
    H->>H: public only? (a requester sees Public articles)
    H->>DB: INSERT ... SELECT (visible article) ON CONFLICT DO UPDATE
    DB-->>H: 1 row (or 0 when the article is not visible)
    H-->>A: found or not
    A-->>S: 204, or 404
    S->>S: reload the article
    S-->>R: "You answered: it helped. You can change your answer."
```

## Mistakes to avoid

- Reading the old vote and then writing the new one. Two taps at once make two rows. One statement with `ON CONFLICT` cannot.
- Storing an `IsStale` flag that a job keeps up to date. Store the review date, and work out "due" when you read.
- Building the tag list from every article. A reader would be offered tags of articles they cannot open.
- Filtering readers by the *working copy's* tags. They read the published version; filter by its tags.
- Calling `now()` inside `review_due`. Take the application's clock as an argument, so a test can move time.
- Letting a tag be anything. A strict alphabet keeps tags safe in addresses, searches and screens.
- Forgetting that `NULL` is not `false`. `MyVote` is `null` before anyone answers, and `ReviewDue` must be `false` for an article never reviewed.
- Giving an old, already-published article no review date. Without one it can never fall due.

## 7. Prove it: tags, votes and due dates

### Tags, with no database

The cleaning function is pure, so its edges are unit tests, and the first row of each theory shows a boundary:

```csharp
// tests/Yasda.Modules.Knowledge.UnitTests/ArticleExtrasTests.cs
    [Fact]
    public void Tags_are_lowercased_trimmed_and_listed_once()
    {
        var tags = ArticleTags.Clean([" VPN ", "vpn", "New-Hire", "", "  "]);

        tags.Should().Equal("vpn", "new-hire");
    }

    [Theory]
    [InlineData("two words")]
    [InlineData("semi;colon")]
    [InlineData("quote'")]
    [InlineData("a_b")]
    public void A_tag_with_anything_but_letters_digits_and_hyphens_is_refused(string tag)
    {
        CodeOf(() => ArticleTags.Clean([tag])).Should().Be(KnowledgeErrors.TagInvalid);
    }

    [Fact]
    public void A_tag_may_be_30_characters_and_not_31()
    {
        ArticleTags.Clean([new string('a', 30)]).Should().HaveCount(1);
        CodeOf(() => ArticleTags.Clean([new string('a', 31)])).Should().Be(KnowledgeErrors.TagInvalid);
    }
```

**Make it fail once.** In `IsAllowed`, change `c == '-'` to `c == '_'`. `Tags_are_lowercased_trimmed_and_listed_once` fails at `New-Hire`, because the hyphen is no longer allowed. Put it back.

### Votes, through the real database

The test that matters is the vote that is changed. It reads the totals as the author, and the person's own answer as the requester:

```csharp
// tests/Yasda.Integration.Tests/KnowledgeExtrasTests.cs
    [Fact]
    public async Task A_reader_votes_once_and_changing_their_mind_replaces_the_vote()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var requester = await factory.ClientFor(Requester);
        var id = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), []);

        (await Vote(requester, id, helpful: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Vote(requester, id, helpful: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var mine = await requester.GetFromJsonAsync<Published>($"/api/kb/articles/{id}");
        var counts = await author.GetFromJsonAsync<Detail>($"/api/articles/{id}");
        counts!.HelpfulVotes.Should().Be(1);
        counts.UnhelpfulVotes.Should().Be(0);
        mine!.MyVote.Should().BeTrue();

        (await Vote(requester, id, helpful: false)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var changed = await author.GetFromJsonAsync<Detail>($"/api/articles/{id}");
        changed!.HelpfulVotes.Should().Be(0);
        changed.UnhelpfulVotes.Should().Be(1);
    }
```

The same "yes" is sent twice, and the total is still one. **Make it fail once.** In `VoteOnArticleHandler`, delete the `ON CONFLICT ... DO UPDATE ...` line. The second vote now hits the table's key and the request fails with a database error. This is also why the key is a *backstop*: even without the `ON CONFLICT`, the table refuses a second row. Put the line back.

### Due dates, with the clock moved

An article cannot be seven months old in a test that runs for seconds. So the test reaches into the database and moves the review date back, and puts the setting back when it is done, because every test shares one database:

```csharp
// tests/Yasda.Integration.Tests/KnowledgeExtrasTests.cs
    [Fact]
    public async Task An_article_is_due_for_review_once_it_is_older_than_the_setting_and_marking_it_reviewed_clears_that()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var id = await PublishArticle(author, editor, KnowledgeApi.UniqueTitle(), []);
        await Backdate(id, months: 7);

        await WithReviewMonths(6, async () =>
        {
            (await author.GetFromJsonAsync<Detail>($"/api/articles/{id}"))!.ReviewDue.Should().BeTrue();
            var due = await author.GetFromJsonAsync<StaffPage>("/api/articles?reviewDue=true&pageSize=100");
            due!.Items.Select(a => a.Id).Should().Contain(id);

            (await editor.PostAsync($"/api/articles/{id}/review", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

            (await author.GetFromJsonAsync<Detail>($"/api/articles/{id}"))!.ReviewDue.Should().BeFalse();
            var after = await author.GetFromJsonAsync<StaffPage>("/api/articles?reviewDue=true&pageSize=100");
            after!.Items.Select(a => a.Id).Should().NotContain(id);
        });
    }
```

The helpers it uses, both from the same file:

```csharp
// tests/Yasda.Integration.Tests/KnowledgeExtrasTests.cs
    private async Task WithReviewMonths(int? months, Func<Task> test)
    {
        var admin = await factory.ClientFor(Admin);
        var before = await admin.GetFromJsonAsync<Settings>("/api/kb/settings");
        (await admin.PutAsJsonAsync("/api/kb/settings", new { reviewAfterMonths = months })).EnsureSuccessStatusCode();
        try
        {
            await test();
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/kb/settings", new { reviewAfterMonths = before!.ReviewAfterMonths })).EnsureSuccessStatusCode();
        }
    }

    private async Task Backdate(long articleId, int months)
    {
        await using var conn = factory.OpenDatabase();
        await conn.ExecuteAsync("UPDATE knowledge.article SET reviewed_utc = now() - make_interval(months => @Months) WHERE id = @Id",
            new { Months = months, Id = articleId });
    }
```

**Make it fail once.** In `knowledge.review_due`, change `<= p_now` to `> p_now`. The article that is seven months old now reads as not due, and its mirror image (a fresh one) as due. Rebuild and run: the first assertion fails. Put it back.

### The rest

| Test | Why it matters |
|---|---|
| `ArticleExtrasTests.No_tags_is_an_empty_list` | `null` means none, never a crash |
| `An_article_may_have_ten_tags_and_not_eleven` | The count's boundary |
| `Tags_are_set_when_the_article_is_created_and_replaced_when_it_is_edited` | `Create` and `Edit` both clean |
| `A_published_version_keeps_the_tags_it_was_published_with` | A draft's new tag does not reach readers early |
| `A_draft_has_no_review_date_and_publishing_sets_it` | Publishing is a review |
| `Marking_an_article_reviewed_sets_the_date_and_is_remembered` | The date, `UpdatedUtc` and the history line |
| `An_article_nobody_has_published_cannot_be_reviewed` | Nothing for readers to be out of date |
| `An_archived_article_cannot_be_reviewed` | Archived articles are closed to change |
| `Reviews_start_switched_off_and_the_months_can_be_set_and_cleared` | `null` is a valid setting |
| `KnowledgeExtrasTests.Tags_are_cleaned_saved_and_shown_on_the_published_article` | Cleaning reaches the readers |
| `A_bad_tag_is_refused_with_its_code` | `KNOWLEDGE-0013` through the API |
| `Readers_filter_by_a_tag_and_the_tag_list_counts_published_articles_they_may_see` | The list leaks nothing about Internal articles |
| `A_tag_is_found_by_the_search_box_too_and_the_staff_list_filters_by_it` | Tags are weighted words in the vector |
| `Different_people_each_have_a_vote_and_nobody_else_sees_how_a_person_voted` | One vote each; only totals are shown |
| `A_vote_on_an_article_the_reader_cannot_see_is_404` | A hidden article cannot be voted on |
| `With_reviews_switched_off_nothing_is_due_however_old` | `NULL` setting means never due |
| `A_draft_nobody_published_is_never_due` | No review date, not due |
| `Only_a_kb_editor_or_admin_marks_an_article_reviewed_and_only_an_admin_sets_the_months` | The roles |
| `KnowledgeExtrasUiTests.A_reader_follows_a_tag_to_the_articles_that_carry_it` | The tag link and the "Showing" line, in a browser |
| `A_reader_says_whether_the_article_helped_and_can_change_their_mind` | The buttons and their message |
| `An_author_adds_tags_and_an_editor_marks_the_published_article_as_reviewed` | The staff screens, end to end |
| `An_admin_switches_article_reviews_on_and_off` | The checkbox reveals the number |

## Let's run it!

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
dotnet run --project src/Yasda.Api
```

Sign in as `agent@yasda.local`, open "Manage articles", and edit a draft: type `VPN, new-hire` in Tags and save. The facts line says "Tags: vpn, new-hire", because the server lowercased them. Submit it for review, sign in as `editor@yasda.local`, and publish it.

Sign in as `requester@yasda.local` and open the knowledge base. A row of tags, each with a count, appears above the list. Click `vpn`: the list shows only articles with that tag, and says "Showing: tagged "vpn"". Open one and press "Yes, it helped": the message says what you answered. Press "No, it didn't": it says the other thing, and the staff page's totals move from one yes to one no.

Finally sign in as `admin@yasda.local`, open "Article reviews", switch the checkbox on and save with the default six months. Nothing is due yet. To see a flag, move one article's date back in `psql`: `UPDATE knowledge.article SET reviewed_utc = now() - interval '7 months' WHERE id = 1;`. Reload "Manage articles" and tick "Only articles due for review": that article is listed with "Review due".

## Let's check!

1. Why are tags a `text[]` on the article and not a table of their own, and what does that cost?
2. Why does a published version keep its own copy of the tags?
3. Why does `ArticleTags.Clean` run inside `Article.Create` and `Article.Edit`, and not in the handler?
4. Why does Dapper need a type handler for `string[]`?
5. How does `INSERT ... ON CONFLICT DO UPDATE` stop a person having two votes, even when two requests arrive at once?
6. What does it mean when the vote handler returns `false`, and why does the API answer 404?
7. Why do we store `ReviewedUtc` and not an `IsStale` flag?
8. Why does `review_due` return `false` and not `NULL` when reviews are off or an article was never reviewed?
9. Why does `review_due` take `p_now` as an argument instead of calling `now()`?
10. What does `MyVote` being `null` mean, and how is it different from `false`?
11. Why does the migration give already-published articles a review date?
12. Why does the tag list only count articles the reader may see?

And that's where this lesson ends. Articles carry tags that readers can follow, readers tell us whether an article helped, and an article nobody has confirmed for a while shows up on an editor's list, judged by a rule an Admin can change any day. Next time, we turn everything we have been storing into answers for the people who run the desk: reports on how well we keep our SLA promises, how long tickets take, how busy each week is, which tickets were late, and which articles help. Good luck, developer!

---

← [Lesson 29 — Search: finding tickets and articles, and answers before a ticket exists](29-search.md) · Next: [Lesson 31 — Reports: are we keeping our promises?](31-reports.md) →
