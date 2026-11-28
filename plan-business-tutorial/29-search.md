# Lesson 29 — Search: Finding Tickets and Articles, and Answers Before a Ticket Exists

Good day, developer! Our search box has worked since lesson 08, and it is honest but crude: it finds the letters you typed, anywhere inside the subject, and nothing else. Type "printer" and you miss "Printers"; type "pena" and you miss "Peña"; type a word that only appears in a reply and you find nothing at all. Today we replace it with real full-text search, in PostgreSQL itself, and we use it for something new: when a requester is writing a ticket, we show the articles that might already answer it. It takes about three hours. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **`SearchText`, grown** | Turns what a person types into a safe PostgreSQL query: every word a prefix, nothing a person types can become query syntax |
| **Search over tickets** | Subject and every message (internal notes only for staff), words matched as prefixes, accents ignored, on a GIN index |
| **Search over articles** | Title, summary and body, with a word in the title counting most |
| **Suggestions** | `GET /api/kb/suggestions?text=`: up to five published articles, best first, any word may match |
| **Two places that use them** | The new-ticket page (for requesters) and the ticket page (for staff) |

## Why we build it this way

### The pain: `ILIKE '%word%'`

Our search is `subject ILIKE '%' || p_search || '%'`. Four things hurt:

- **It reads every row.** A leading `%` means the database cannot use an index, so it looks at every ticket, every time. Fine for a hundred tickets; not for a hundred thousand.
- **It matches the wrong things.** `%print%` also finds "blueprint". And it cannot find "Printers" from "printer".
- **It ignores accents the wrong way.** "Peña" and "Pena" are different strings, so a person with the keyboard that has no ñ finds nothing.
- **It only sees the subject.** The word that identifies the problem is often in the details, or in a reply.

### The fix: full-text search

PostgreSQL has search built in. Two ideas, and one is new vocabulary:

- A **`tsvector`** is a document broken into its words, with positions. `to_tsvector('simple', 'Printer is jammed')` gives `'is':2 'jammed':3 'printer':1`.
- A **`tsquery`** is a question about words. `to_tsquery('simple', 'pri:*')` means "any word that starts with pri". The `@@` operator asks "does this vector match this query?".

And a **GIN index** (Generalized Inverted Index) over the vector works like the index at the back of a book: for each word, the list of rows that contain it. A prefix search becomes "look up the words starting with `pri`", not "read everything".

Three more decisions:

- **The `simple` configuration.** PostgreSQL ships with language configurations such as `english`, which stem words (`printers` becomes `printer`) and drop stop words. `simple` does neither: words are matched as typed, lowercased. Our people write in English and in Filipino and in a mix of both ("Taglish"), and an English stemmer would mangle the Filipino. A prefix covers most of what stemming would.
- **`unaccent`.** An extension that strips accents, so "Peña" matches "Pena" from both sides.
- **Prefixes.** `pri:*`. Every word a person types matches as a prefix, and all of them must match: "pri jam" finds the "printer" ticket about a "paper jam".

### Now, let's be honest about the cost here

- **`unaccent` is not `IMMUTABLE`.** PostgreSQL only builds an index on an expression that always gives the same answer for the same input, and `unaccent` is declared as not promising that (it reads a dictionary that *could* change). We wrap it in our own function and declare the wrapper `IMMUTABLE`. That is a promise we make: the dictionary never changes. If someone edits the dictionary, the index goes stale until it is rebuilt.
- **No stemming and no synonyms.** "Printers" does not find "printer" from the other direction (typing the longer word). The prefix only helps one way.
- **Rank is a rough guide.** `ts_rank` puts a title match above a body match, and that is all it knows.
- **It lives in the database, not in our C#.** That is where the data is, so it is the fast place. But it is one more thing the database has to be installed with: the `unaccent` extension.

## 1. Is `unaccent` installed?

`unaccent` is one of PostgreSQL's extras (its "contrib" modules). Check that your server has it:

```bash
psql -U yasda_dev -h localhost -d yasda -c "SELECT name FROM pg_available_extensions WHERE name = 'unaccent'"
```

```
   name
----------
 unaccent
(1 row)
```

If you get zero rows: on Fedora, `sudo dnf install postgresql-contrib` and restart the server (lesson 05 now installs it up front). The Windows installer, Homebrew, Ubuntu and the `postgres:18` container the tests use all include it.

Creating an extension normally needs a superuser, but PostgreSQL marks a few as **trusted**, and `unaccent` is one of them. The migrations run as the schema's owner, so `CREATE EXTENSION IF NOT EXISTS unaccent` just works.

## 2. What a person typed, as a safe query

We already have `SearchText.ForLike` from lesson 08. Now it learns two more jobs. Open the file and replace it with:

```csharp
// src/Shared/Yasda.Shared.BuildingBlocks/Abstractions/SearchText.cs (changed: the whole file)
namespace Yasda.Shared.BuildingBlocks;

// For the SQL functions' ILIKE '%' || p_search || '%': trimmed, null when blank, and with LIKE's own wildcards escaped,
// so a search for "50%" finds "50%" instead of everything that contains "50".
public static class SearchText
{
    private const int MostWords = 10;
    private const int LongestWord = 40;

    public static string? ForLike(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return text.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
    }

    // For full-text search with PostgreSQL's to_tsquery: every word, each matching as a prefix, all of them required.
    // "pri jam" becomes "pri:* & jam:*", which finds "printer" and "paper jam". null when there is no word.
    // The words keep only letters and digits, so nothing a person types can become query syntax.
    public static string? ForTsQuery(string? text)
    {
        var words = WordsOf(text);
        if (words.Count == 0) return null;
        return string.Join(" & ", words.Select(w => w + ":*"));
    }

    // The same words, but any one of them is enough: for suggestions, where "printer jam" should still find an article about printers.
    public static string? ForAnyWord(string? text)
    {
        var words = WordsOf(text);
        if (words.Count == 0) return null;
        return string.Join(" | ", words.Select(w => w + ":*"));
    }

    private static List<string> WordsOf(string? text)
    {
        var words = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return words;

        var current = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                current.Append(c);
                continue;
            }
            AddWord(words, current);
        }
        AddWord(words, current);
        return words;
    }

    // Ends the word being collected, if there is one. Long words are cut, and only the first few words count.
    private static void AddWord(List<string> words, System.Text.StringBuilder current)
    {
        if (current.Length == 0) return;
        if (words.Count < MostWords)
        {
            var word = current.ToString();
            if (word.Length > LongestWord) word = word[..LongestWord];
            words.Add(word);
        }
        current.Clear();
    }
}
```

`ForLike` is unchanged. The new part is the reason for the whole method: **a `tsquery` has its own syntax.** `&` means and, `|` means or, `!` means not, `:*` means prefix, `(` and `)` group. If we pasted what a person typed into it, a search for `a & (b` would be a syntax error, and a search for `!printer` would mean something nobody intended. A parameterized query already stops SQL injection, but it cannot stop a person writing *query-language* syntax inside a value.

So we never paste. We **rebuild** the query from the one thing we trust: the words. A word here is a run of letters and digits (`char.IsLetterOrDigit` is true for `ñ` and for `5`). Everything else is a separator and is thrown away. Then we write the syntax ourselves: each word gets `:*`, and they are joined with `&` (`ForTsQuery`, everything must match) or `|` (`ForAnyWord`, one is enough). Two limits keep a mischievous person from making an enormous query: only the first ten words count, and a word longer than forty characters is cut.

Notice that `'; DROP TABLE x; --` becomes `DROP:* & TABLE:* & x:*`. The quote, the semicolon and the dashes are gone, and what is left is three harmless words.

## 3. Tickets: the words and the index

The SQL goes in two parts. The first holds the building blocks and the indexes; the second changes the queue's function to use them.

```sql
-- src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Sql/Functions/tickets.search_text.v1.sql
-- Full-text search pieces. unaccent is not IMMUTABLE, so an index can't use it directly; these wrappers promise it is (it is: the
-- dictionary never changes), which lets the index below be built on them. 'simple' means no stemming: words are matched as typed,
-- so Taglish works, and a prefix ("pri:*") finds "printer".
CREATE EXTENSION IF NOT EXISTS unaccent WITH SCHEMA public;

CREATE OR REPLACE FUNCTION tickets.search_vector(p_text text)
RETURNS tsvector
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_text, '')));
$$;

-- The query the handler built with SearchText.ForTsQuery, unaccented the same way as the text it is matched against.
CREATE OR REPLACE FUNCTION tickets.search_query(p_query text)
RETURNS tsquery
LANGUAGE sql STABLE PARALLEL SAFE
AS $$
    SELECT to_tsquery('simple', public.unaccent('public.unaccent'::regdictionary, p_query));
$$;

CREATE INDEX ix_ticket_search ON tickets.ticket USING gin (tickets.search_vector(subject));
CREATE INDEX ix_ticket_message_search ON tickets.ticket_message USING gin (tickets.search_vector(body));
```

Let's read it piece by piece.

- **`public.unaccent('public.unaccent'::regdictionary, ...)`** is the form of `unaccent` that takes its dictionary as an argument. The one-argument form looks the dictionary up by the current `search_path`, which is why it is only `STABLE`. Naming the dictionary makes the call depend on nothing but its inputs, and that is what lets us honestly say `IMMUTABLE`. It is also schema-qualified (`public.unaccent`), like all the SQL we write, so it does not depend on where the connection happens to look first.
- **`coalesce(p_text, '')`** turns a missing text into an empty one, so a ticket with no body does not make the whole vector `NULL`.
- **`search_vector` is `IMMUTABLE`; `search_query` is only `STABLE`.** A query is built per request and is never stored in an index, so it does not need the promise.
- **`PARALLEL SAFE`** lets PostgreSQL use several workers on a big search.
- **Two indexes.** One on the subject, one on every message body. The GIN index is built on `tickets.search_vector(subject)`, so a `WHERE tickets.search_vector(subject) @@ ...` can use it. PostgreSQL will only use an index when the query uses the *same expression*, which is why we always go through the wrapper.

Now the queue's functions. Two files hold the pair in your project, because the queue's function changed more often than its count: `search_tickets` as lesson 24 left it is in `tickets.search_tickets.v4.sql`, and `count_tickets` as lesson 18 left it is still in `tickets.search_tickets.v3.sql`. We are changing the arguments of both, so they come together again in a new file, `tickets.search_tickets.v5.sql`: copy the `CREATE OR REPLACE FUNCTION tickets.search_tickets(...)` from v4, and the `CREATE OR REPLACE FUNCTION tickets.count_tickets(...)` from v3, into it, one after the other. Then make these two changes, to **both** functions. First the parameters. The new `p_query` carries the words as a `tsquery` string, and `p_include_internal` says whether internal notes may be searched (they may, for staff). In each function's parameter list, right after `p_search text,` on the first line, add the two:

```sql
-- tickets.search_tickets.v5.sql, in both functions' parameter lists
-- Before:
--     ..., p_search text,
--     p_team_ids bigint[], p_no_team boolean, ...
-- After:
    ..., p_search text,
    p_query text, p_include_internal boolean,
    p_team_ids bigint[], p_no_team boolean, ...
```

Then the `WHERE` line, in both functions:

```sql
-- tickets.search_tickets.v5.sql, in both functions
-- Before:
--   AND (p_search IS NULL OR t.subject ILIKE '%' || p_search || '%' OR t.requester_name ILIKE '%' || p_search || '%'
--        OR t.id::text = p_search)
-- After:
      AND (p_search IS NULL OR t.id::text = p_search OR t.requester_name ILIKE '%' || p_search || '%'
           OR tickets.search_vector(t.subject) @@ tickets.search_query(p_query)
           OR EXISTS (SELECT 1 FROM tickets.ticket_message m
                      WHERE m.ticket_id = t.id AND (p_include_internal OR NOT m.is_internal)
                        AND tickets.search_vector(m.body) @@ tickets.search_query(p_query)))
```

Read the new `WHERE` as four ways to match, joined by `OR`:

1. The search is exactly the ticket's number: `#42` finds ticket 42.
2. The search is part of the requester's name, with the old `ILIKE`. Names are short and we want "ana" to find "Ana", so a substring is right here.
3. The subject matches the words.
4. *Any* message of the ticket matches the words, and a message that is an internal note only counts when `p_include_internal` is true.

That last condition is the privacy rule, and it lives in the SQL. A requester searching for a word that appears only in an agent's internal note finds nothing, because the note is not even looked at.

Why `p_search` and `p_query` both? `p_search` is the person's text made safe for `LIKE` (for the name), `p_query` is the same text rebuilt as a `tsquery`. When the text is only punctuation, `ForTsQuery` returns `null` and the full-text branches never match, but `p_search` is not `null`. So a search for `%` finds nothing at all, which is better than finding everything.

The handler passes the two new arguments. In `SearchTicketsHandler.cs`:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/SearchTickets/SearchTicketsHandler.cs (changed)
// Before:  Search = SearchText.ForLike(q.Search), TeamIds = ..., NoTeam = noTeam,
// After:
            Search = SearchText.ForLike(q.Search), Query = SearchText.ForTsQuery(q.Search), IncludeInternal = isStaff,
            TeamIds = new BigintArrayParameter(teamIds), NoTeam = noTeam,
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/SearchTickets/SearchTicketsHandler.cs (changed, the two calls in the SQL text)
            SELECT * FROM tickets.search_tickets(@RequesterId, @Status, @Priority, @AssigneeId, @Unassigned, @Search, @Query, @IncludeInternal, @TeamIds, @NoTeam, @Sort, @Desc, @Page, @PageSize);
            SELECT tickets.count_tickets(@RequesterId, @Status, @Priority, @AssigneeId, @Unassigned, @Search, @Query, @IncludeInternal, @TeamIds, @NoTeam);
```

`isStaff` is the same flag the handler already had for hiding the SLA columns from requesters.

Now the migration. We change a function's *arguments*, so `CREATE OR REPLACE` cannot do it: PostgreSQL treats the new arguments as a new function, and the old one would remain. The migration drops the old pair by signature, then creates the new:

```bash
dotnet ef migrations add AddTicketSearch --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Migrations/<timestamp>_AddTicketSearch.cs (the file EF Core made; replace its content)
using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Tickets.Infrastructure.Migrations
{
    // Full-text search over a ticket's subject and messages. The model did not change, so EF Core generated nothing: this migration
    // is all hand-written SQL.
    public partial class AddTicketSearch : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddTicketSearch).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("tickets.search_text.v1.sql"));
            migrationBuilder.Sql("DROP FUNCTION tickets.count_tickets(bigint, text, text, bigint, boolean, text, bigint[], boolean);");
            migrationBuilder.Sql("DROP FUNCTION tickets.search_tickets(bigint, text, text, bigint, boolean, text, bigint[], boolean, text, boolean, integer, integer);");
            migrationBuilder.Sql(Sql("tickets.search_tickets.v5.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.count_tickets(bigint, text, text, bigint, boolean, text, text, boolean, bigint[], boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.search_tickets(bigint, text, text, bigint, boolean, text, text, boolean, bigint[], boolean, text, boolean, integer, integer);");
            migrationBuilder.Sql("DROP INDEX IF EXISTS tickets.ix_ticket_message_search;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS tickets.ix_ticket_search;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.search_query(text);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.search_vector(text);");
            // v3 holds both functions as they were before v4 changed the queue's columns; v4 then puts search_tickets right again.
            migrationBuilder.Sql(Sql("tickets.search_tickets.v3.sql"));
            migrationBuilder.Sql("DROP FUNCTION tickets.search_tickets(bigint, text, text, bigint, boolean, text, bigint[], boolean, text, boolean, integer, integer);");
            migrationBuilder.Sql(Sql("tickets.search_tickets.v4.sql"));
        }
    }
}
```

Look at the order. In `Up`, the building blocks come *first*, because a SQL function's body is checked when it is created, and `search_tickets.v5` mentions `tickets.search_vector`. In `Down`, everything runs in reverse: the indexes go before the function they are built on, because PostgreSQL refuses to drop a function an index still uses. And `Down` ends by putting the queue back as lesson 24 left it. `v3` brings back both functions as they were, then its `search_tickets` is dropped (the signature is the same, but v3 returns fewer columns, and `CREATE OR REPLACE` cannot change them) and `v4` makes it right again.

Now run the tests and see what we broke:

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
```

You should see exactly two failures, and both are good ones: a search for `%` that used to find the ticket containing `50%`, and the test that says nothing of ours lands in the `public` schema. We will come back to both in step 7.

## 4. Articles: a word in the title counts most

Articles are searched the same way, with one addition. A title match should beat a body match, and PostgreSQL can do that: **`setweight`** labels the words of a vector with a weight, `A` the highest down to `D`. `ts_rank` then puts the best-weighted match first.

```sql
-- src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Sql/Functions/knowledge.search_text.v1.sql
-- Full-text search pieces for articles (see tickets.search_text for why the wrappers exist). A word in the title counts most, then the
-- summary, then the body: ts_rank uses those weights to put the best match first. 'simple' means no stemming; "pri:*" finds "printer".
CREATE EXTENSION IF NOT EXISTS unaccent WITH SCHEMA public;

CREATE OR REPLACE FUNCTION knowledge.article_vector(p_title text, p_summary text, p_body text)
RETURNS tsvector
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_title, ''))), 'A')
        || setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_summary, ''))), 'B')
        || setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_body, ''))), 'C');
$$;

-- The query the handler built with SearchText.ForTsQuery, unaccented the same way as the text it is matched against.
CREATE OR REPLACE FUNCTION knowledge.search_query(p_query text)
RETURNS tsquery
LANGUAGE sql STABLE PARALLEL SAFE
AS $$
    SELECT to_tsquery('simple', public.unaccent('public.unaccent'::regdictionary, p_query));
$$;

CREATE INDEX ix_article_search ON knowledge.article USING gin (knowledge.article_vector(title, summary, body));
CREATE INDEX ix_article_version_search ON knowledge.article_version USING gin (knowledge.article_vector(title, summary, body));
```

`||` joins two vectors into one, keeping each word's weight. So one `article_vector` holds the title's words as `A`, the summary's as `B` and the body's as `C`. Two indexes, because there are two tables to search: `knowledge.article` is the working copy staff edit, and `knowledge.article_version` is what readers see (lesson 21).

Four functions use it. Each pair, the staff list and the readers' list, is a `search` function and a `count` function. Copy `knowledge.search_articles.v1.sql` to `.v2.sql` and `knowledge.search_published_articles.v1.sql` to `.v2.sql`, and change three things in each of the four functions. The parameter is renamed, because it is now a `tsquery` and not a `LIKE` pattern:

```sql
-- knowledge.search_articles.v2.sql: search_articles and count_articles. knowledge.search_published_articles.v2.sql: search_published_articles and count_published_articles
-- Before: p_search text
-- After:  p_query text
```

and the `WHERE` line changes from `ILIKE` to the vector. For the staff list (`a` is the working copy):

```sql
-- knowledge.search_articles.v2.sql, in both functions
-- Before: WHERE (p_search IS NULL OR a.title ILIKE '%' || p_search || '%' OR a.summary ILIKE '%' || p_search || '%')
-- After:
    WHERE (p_query IS NULL OR knowledge.article_vector(a.title, a.summary, a.body) @@ knowledge.search_query(p_query))
```

and for the readers' list (`v` is the published version):

```sql
-- knowledge.search_published_articles.v2.sql, in both functions
-- Before: AND (p_search IS NULL OR v.title ILIKE '%' || p_search || '%' OR v.summary ILIKE '%' || p_search || '%')
-- After:
      AND (p_query IS NULL OR knowledge.article_vector(v.title, v.summary, v.body) @@ knowledge.search_query(p_query))
```

Also change the `-- ...` comment above each function to say `p_query is the search words as a tsquery (SearchText.ForTsQuery)`. Articles are searched by their **body** now too, which `ILIKE` never did.

The handlers pass the `tsquery` instead of the `LIKE` text. In `SearchArticlesHandler.cs` and `BrowsePublishedArticlesHandler.cs`:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/SearchArticles/SearchArticlesHandler.cs (changed)
// Before: var args = new { Search = SearchText.ForLike(q.Search), q.Status, ...
// After:
        var args = new { Query = SearchText.ForTsQuery(q.Search), q.Status, q.Visibility, Mine = mine, q.Sort, q.Desc, q.Page, q.PageSize };
// and in the two SQL lines: (@Search, ...) becomes (@Query, ...)
            SELECT * FROM knowledge.search_articles(@Query, @Status, @Visibility, @Mine, @Sort, @Desc, @Page, @PageSize);
            SELECT knowledge.count_articles(@Query, @Status, @Visibility, @Mine);
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/BrowsePublishedArticles/BrowsePublishedArticlesHandler.cs (changed)
            SELECT * FROM knowledge.search_published_articles(@Query, @PublicOnly, @Sort, @Desc, @Page, @PageSize);
            SELECT knowledge.count_published_articles(@Query, @PublicOnly);
            """, new { Query = SearchText.ForTsQuery(q.Search), PublicOnly = publicOnly, q.Sort, q.Desc, q.Page, q.PageSize }, cancellationToken: ct));
```

The reader's rule from lesson 21 is untouched: the visibility and archived conditions sit above the search condition in the same `WHERE`, so a search never widens what a requester may see.

## 5. Suggested answers

Search answers a question someone typed into a search box. A **suggestion** answers a question they have not asked yet: while a requester writes the subject of a new ticket, we look for published articles that might already solve it.

The difference from search: for suggestions, *any* word may match (`ForAnyWord`, joined with `|`), because someone who writes "printer is not printing since morning" would otherwise match nothing that contains all six words. The best matches come first, and we show only five.

```sql
-- src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Sql/Functions/knowledge.suggest_articles.v1.sql
-- The published articles most likely to answer a question: any word may match, the best match first. p_query comes from
-- SearchText.ForAnyWord. p_public_only hides the Internal ones, as in search_published_articles.
CREATE OR REPLACE FUNCTION knowledge.suggest_articles(p_query text, p_public_only boolean, p_limit integer)
RETURNS TABLE (id bigint, title text, summary text)
LANGUAGE sql STABLE
AS $$
    SELECT a.id, v.title::text, v.summary::text
    FROM knowledge.article a
    JOIN knowledge.article_version v ON v.article_id = a.id AND v.number = a.current_version
    WHERE a.status <> 'Archived' AND a.current_version > 0
      AND (NOT p_public_only OR v.visibility = 'Public')
      AND knowledge.article_vector(v.title, v.summary, v.body) @@ knowledge.search_query(p_query)
    ORDER BY ts_rank(knowledge.article_vector(v.title, v.summary, v.body), knowledge.search_query(p_query)) DESC, v.published_utc DESC, a.id DESC
    LIMIT p_limit;
$$;
```

The `WHERE` is the readers' rule again: published, not archived, and `Public` unless the caller is staff. The `ORDER BY ts_rank(...) DESC` is where the weights pay off: an article with the word in its title ranks above one that has it in the body. Ties go to the newest.

When `p_query` is `null` (nothing to search for), `@@ search_query(NULL)` is `NULL`, which is not true, so no rows come back. That is exactly what we want: no words, no suggestions.

The handler, the validator and the endpoint, in the shape of every query feature since lesson 08:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/SuggestArticles/SuggestArticlesHandler.cs (new)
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
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/SuggestArticles/SuggestArticlesEndpoint.cs (new)
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Knowledge.Features;

internal static class SuggestArticlesEndpoint
{
    // Anyone signed in: a requester is offered answers before filing a ticket, an agent while working one.
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/kb/suggestions", async ([AsParameters] SuggestArticlesQuery query, SuggestArticlesHandler handler, CancellationToken ct) =>
        {
            var articles = await handler.HandleAsync(query, ct);
            return TypedResults.Ok(articles);
        })
        .RequireAuthorization();
    }
}
```

Register the handler and map the endpoint in `KnowledgeModule.cs`:

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/KnowledgeModule.cs (added)
        services.AddScoped<SuggestArticlesHandler>();
        // ...
        SuggestArticlesEndpoint.Map(knowledge);
```

Notice `KnowledgeRoles.IsWriter`: the same helper the readers' list uses to decide who sees Internal articles (lesson 21). The rule "a requester never sees an internal article" now has one more place it must hold, and it holds by passing the same flag to the same kind of SQL condition.

Finally the migration, hand-written like the Tickets one:

```bash
dotnet ef migrations add AddArticleSearch --project src/Modules/Knowledge/Yasda.Modules.Knowledge --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Migrations/<timestamp>_AddArticleSearch.cs (the file EF Core made; replace its content)
using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Knowledge.Infrastructure.Migrations
{
    // Full-text search over articles, and suggestions. The model did not change, so this migration is all hand-written SQL.
    public partial class AddArticleSearch : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddArticleSearch).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("knowledge.search_text.v1.sql"));

            // The parameter is renamed (p_search is now p_query), and CREATE OR REPLACE cannot rename a parameter: drop, then create.
            migrationBuilder.Sql("DROP FUNCTION knowledge.count_published_articles(text, boolean);");
            migrationBuilder.Sql("DROP FUNCTION knowledge.search_published_articles(text, boolean, text, boolean, integer, integer);");
            migrationBuilder.Sql("DROP FUNCTION knowledge.count_articles(text, text, text, bigint);");
            migrationBuilder.Sql("DROP FUNCTION knowledge.search_articles(text, text, text, bigint, text, boolean, integer, integer);");
            migrationBuilder.Sql(Sql("knowledge.search_articles.v2.sql"));
            migrationBuilder.Sql(Sql("knowledge.search_published_articles.v2.sql"));
            migrationBuilder.Sql(Sql("knowledge.suggest_articles.v1.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.suggest_articles(text, boolean, integer);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.count_published_articles(text, boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.search_published_articles(text, boolean, text, boolean, integer, integer);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.count_articles(text, text, text, bigint);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.search_articles(text, text, text, bigint, text, boolean, integer, integer);");
            migrationBuilder.Sql(Sql("knowledge.search_articles.v1.sql"));
            migrationBuilder.Sql(Sql("knowledge.search_published_articles.v1.sql"));
            migrationBuilder.Sql("DROP INDEX IF EXISTS knowledge.ix_article_version_search;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS knowledge.ix_article_search;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.search_query(text);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.article_vector(text, text, text);");
        }
    }
}
```

A small trap in `Down`: the old functions are re-created *before* the new vector function is dropped, but they do not use it, so the order does not matter there. It would matter the other way round, if anything still used `article_vector` while we tried to drop it.

Your migration history now has these two extra migrations. The reference build, which squashes each module into one `InitialCreate` and one `AddReadFunctions`, has these same functions edited in place. The result in the database is identical.

## 6. The screens

The model first. The browser app needs the shape of a suggestion:

```csharp
// src/Yasda.Web/Models/Models.cs (added)
public sealed record SuggestedArticle(long Id, string Title, string Summary);
```

One component serves both pages. It takes the text and a heading, asks the API, and draws nothing at all until there is something to show:

```razor
@* src/Yasda.Web/Shared/SuggestedArticles.razor (new) *@
@inject ApiClient Api

@* Published articles that may answer what has been written so far. Shows nothing until there is something to suggest. *@
@if (_articles.Count > 0)
{
    <section aria-labelledby="suggested">
        <h2 id="suggested">@Heading</h2>
        <ul>
            @foreach (var article in _articles)
            {
                <li><a href="kb/@article.Id">@article.Title</a>: @article.Summary</li>
            }
        </ul>
    </section>
}

@code {
    [Parameter, EditorRequired] public string Text { get; set; } = "";
    [Parameter, EditorRequired] public string Heading { get; set; } = "";

    private const int ShortestText = 3;
    private List<SuggestedArticle> _articles = [];
    private string _loadedFor = "";

    protected override async Task OnParametersSetAsync()
    {
        var text = Text.Trim();
        if (text == _loadedFor) return;
        _loadedFor = text;

        _articles = [];
        if (text.Length < ShortestText) return;

        var found = await Api.Get<List<SuggestedArticle>>($"api/kb/suggestions?text={Uri.EscapeDataString(text)}");
        if (found is not null) _articles = found;
    }
}
```

`OnParametersSetAsync` runs every time the page re-draws the component, which can be many times for one piece of text. The `_loadedFor` check makes sure we ask the API only when the text actually changed. And a text shorter than three characters asks nothing: "pr" matches half the knowledge base and helps nobody.

On the new-ticket page, we want the suggestions to appear when the person has *finished* the subject, not on every key. A Blazor `InputText` reports a change when it loses focus, and `@bind-Value:after` (you used it in lesson 18) runs a method right after the bound value changes:

```razor
@* src/Yasda.Web/Pages/Tickets/NewTicket.razor (changed) *@
@* Before: <InputText id="subject" @bind-Value="_subject" maxlength="200" required aria-describedby="subject-hint" /> *@
@* After: *@
        <InputText id="subject" @bind-Value="_subject" @bind-Value:after="SubjectWritten" maxlength="200" required aria-describedby="subject-hint" />
```

```razor
@* src/Yasda.Web/Pages/Tickets/NewTicket.razor (added, right after the subject's field) *@
    <SuggestedArticles Text="@_suggestFor" Heading="These articles may answer your question" />
```

```csharp
// src/Yasda.Web/Pages/Tickets/NewTicket.razor (added, in @code)
    // The subject once the person has finished typing it (the field reports a change when it loses focus): what suggestions are looked up for.
    private string _suggestFor = "";

    private void SubjectWritten()
    {
        _suggestFor = _subject;
    }
```

Why a second field, `_suggestFor`, and not give the component `_subject` directly? Because `_subject` changes with every key, and the component would then ask the API with every key. `_suggestFor` is only updated when the field loses focus.

On the ticket page, an agent working a ticket sees what the knowledge base has on the same subject, including internal articles. It only makes sense while the ticket is still being worked on:

```razor
@* src/Yasda.Web/Pages/Tickets/TicketPage.razor (added, before the conversation) *@
    @if (IsStaff && !_ticket.IsFinished)
    {
        <SuggestedArticles Text="@_ticket.Subject" Heading="Articles that may help" />
    }
```

The requester sees suggestions *before* the ticket exists, because that is when they save everyone time. The agent sees them *on* the ticket, because that is when they save the agent time. Same component, two moments.

## How a request flows

```mermaid
sequenceDiagram
    participant P as Requester
    participant S as New-ticket page
    participant A as /api/kb/suggestions
    participant H as SuggestArticlesHandler
    participant DB as PostgreSQL
    P->>S: types "Printer is jammed" in Subject, leaves the field
    S->>A: GET ?text=Printer%20is%20jammed
    A->>H: query (validated: at most 500 characters)
    H->>H: ForAnyWord: "Printer:* | is:* | jammed:*"
    H->>H: role is not staff, so public only
    H->>DB: suggest_articles(query, true, 5)
    DB->>DB: GIN index finds articles with any of the words
    DB-->>H: five rows, best rank first
    H-->>S: list of title and summary
    S-->>P: "These articles may answer your question"
```

## Mistakes to avoid

- Pasting the person's text into a `tsquery`. Their `&`, `|` and `!` become the query's. Rebuild the query from the words.
- Calling the one-argument `unaccent` inside an index expression. It is not `IMMUTABLE`, and PostgreSQL will refuse the index. Use the wrapper.
- Writing the search condition differently from the index's expression. If the `WHERE` says `to_tsvector(subject)` and the index says `search_vector(subject)`, PostgreSQL sees two different expressions and does not use the index.
- Using an English configuration for a Taglish desk. `english` stems words, and stems Filipino words into nonsense.
- Searching internal notes for a requester. The `p_include_internal` condition belongs in the SQL, not in the screen.
- Renaming a function's parameter with `CREATE OR REPLACE`. PostgreSQL refuses; drop the function first.
- Asking the API for suggestions on every key. Wait until the field loses focus, and wait for three characters.
- Treating `ts_rank` as a promise. It is a rough guide, and two articles with equal weights may come back in either order.

## 7. Prove it: words, accents and who may see what

The unit tests cover `SearchText`, because it is a pure function. The integration tests cover the SQL, because only a real PostgreSQL can tell us whether the index, the unaccent and the privacy conditions work.

### The words

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/SearchTextTests.cs (new)
using AwesomeAssertions;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.UnitTests;

// The words a person types, turned into the query PostgreSQL's full-text search understands.
public class SearchTextTests
{
    [Fact]
    public void Every_word_becomes_a_prefix_and_all_are_required()
    {
        SearchText.ForTsQuery("pri jam").Should().Be("pri:* & jam:*");
    }

    [Fact]
    public void For_suggestions_any_word_is_enough()
    {
        SearchText.ForAnyWord("printer jam").Should().Be("printer:* | jam:*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("&|!():*<->")]
    public void Nothing_to_search_for_is_null(string? text)
    {
        SearchText.ForTsQuery(text).Should().BeNull();
        SearchText.ForAnyWord(text).Should().BeNull();
    }

    [Theory]
    [InlineData("a:* & (b", "a:* & b:*")]
    [InlineData("can't", "can:* & t:*")]
    [InlineData("'; DROP TABLE x; --", "DROP:* & TABLE:* & x:*")]
    public void Punctuation_never_reaches_the_query(string text, string expected)
    {
        SearchText.ForTsQuery(text).Should().Be(expected);
    }

    [Fact]
    public void Accented_letters_and_digits_stay_in_words()
    {
        SearchText.ForTsQuery("Peña 2nd-floor").Should().Be("Peña:* & 2nd:* & floor:*");
    }

    [Fact]
    public void Only_the_first_ten_words_count_and_long_words_are_cut()
    {
        var many = string.Join(" ", Enumerable.Range(1, 15).Select(i => $"w{i}"));
        var longWord = new string('a', 100);

        SearchText.ForTsQuery(many)!.Split(" & ").Should().HaveCount(10);
        SearchText.ForTsQuery(longWord).Should().Be(new string('a', 40) + ":*");
    }
}
```

`[Theory]` with `[InlineData]` is one test run once per row, so four inputs that all mean "nothing to search for" are one test. You met it in lesson 02.

**Make it fail once.** In `WordsOf`, change `char.IsLetterOrDigit(c)` to `char.IsLetterOrDigit(c) || c == '&'`. The `Punctuation_never_reaches_the_query` row `a:* & (b` now produces a query with a stray `&`, and the test fails. This is the test that keeps a person from writing query syntax. Put it back.

### Through the real database

Each integration test files tickets with a *unique made-up word* (`"zq" + Guid`), so tests that share one database never find each other's tickets. The first three prove what the old search could not do:

```csharp
// tests/Yasda.Integration.Tests/SearchTests.cs (new, abridged: the helpers FileTicket, TicketsFound and PublishArticle are in the reference build)
    [Fact]
    public async Task A_word_found_as_a_prefix_matches_the_subject()
    {
        var requester = await factory.ClientFor(Requester);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var id = await FileTicket(requester, $"{word}printer is jammed", "Nothing else.");
        var agent = await factory.ClientFor(Agent);

        (await TicketsFound(agent, word[..6])).Should().Contain(id);
        (await TicketsFound(agent, word + "printer jam")).Should().Contain(id);
    }

    [Fact]
    public async Task Accents_do_not_matter_in_either_direction()
    {
        var requester = await factory.ClientFor(Requester);
        var word = "zq" + Guid.NewGuid().ToString("N")[..8];
        var withAccent = await FileTicket(requester, $"{word} Peña can't sign in", "Nothing else.");
        var agent = await factory.ClientFor(Agent);

        (await TicketsFound(agent, $"{word} Pena")).Should().Contain(withAccent);
        (await TicketsFound(agent, $"{word} Peña")).Should().Contain(withAccent);
    }
```

And the privacy test, the one that matters most:

```csharp
// tests/Yasda.Integration.Tests/SearchTests.cs
    [Fact]
    public async Task The_text_of_a_message_is_searched_and_internal_notes_only_for_staff()
    {
        var requester = await factory.ClientFor(Requester);
        var agent = await factory.ClientFor(Agent);
        var inMessage = "zq" + Guid.NewGuid().ToString("N")[..8];
        var inNote = "zq" + Guid.NewGuid().ToString("N")[..8];
        var id = await FileTicket(requester, "Something is slow", $"It started after {inMessage}.");
        (await agent.PostAsJsonAsync($"/api/tickets/{id}/replies", new { body = $"Checking {inNote}.", isInternal = true })).EnsureSuccessStatusCode();

        (await TicketsFound(requester, inMessage)).Should().Contain(id);
        (await TicketsFound(agent, inMessage)).Should().Contain(id);
        (await TicketsFound(agent, inNote)).Should().Contain(id);
        (await TicketsFound(requester, inNote)).Should().NotContain(id);
    }
```

**Make it fail once.** In `tickets.search_tickets.v5.sql`, in the `EXISTS` subquery of `search_tickets`, delete `(p_include_internal OR NOT m.is_internal)` and its `AND`. Rebuild and run: the last line fails, because a requester now finds a ticket by a word that is only in an agent's internal note. That is a leak of something the requester must never see. Put it back.

### The rest

| Test | Why it matters |
|---|---|
| `SearchTextTests.Every_word_becomes_a_prefix_and_all_are_required` | The core translation, `pri jam` to `pri:* & jam:*` |
| `For_suggestions_any_word_is_enough` | `|` for suggestions, `&` for search |
| `Nothing_to_search_for_is_null` | Blank and all-punctuation text means "no filter", not an error |
| `Punctuation_never_reaches_the_query` | Query syntax and SQL-looking text become harmless words |
| `Accented_letters_and_digits_stay_in_words` | `ñ` and `2nd` are word characters |
| `Only_the_first_ten_words_count_and_long_words_are_cut` | A mischievous person cannot make a huge query |
| `SearchTests.Every_word_must_match` | A word nothing contains makes the ticket drop out |
| `A_requester_searching_never_gets_someone_elses_ticket` | Search obeys the requester filter, like everything else |
| `A_search_cannot_inject_query_syntax` | `&`, `| !`, `a:* & (b`, SQL and `<->` all answer 200 |
| `Articles_are_found_by_a_word_in_the_body_too` | The body is searched; staff and readers both |
| `Suggestions_put_the_best_article_first_and_find_it_with_any_word` | Title outranks body; extra unrelated words do not stop the match |
| `Suggestions_hide_internal_articles_from_a_requester_but_not_from_staff` | The reader rule holds for suggestions too |
| `Suggestions_for_nothing_are_nothing` | Blank and missing text give an empty list, not an error |
| `SuggestionUiTests.A_requester_writing_a_subject_is_offered_the_articles_that_may_answer_it` | The whole path, in the browser |
| `SuggestionUiTests.A_subject_nothing_matches_offers_nothing` | The heading does not appear for no suggestions |
| `SuggestionUiTests.An_agent_working_a_ticket_sees_articles_that_may_help_including_internal_ones` | Staff get internal articles on the ticket; the requester does not get the heading |

### Two tests from earlier lessons change

Running the suite after step 3, you saw one failure; here are the two things the new search changed.

**The percent-sign test is replaced.** Lesson 08 had `A_search_for_a_percent_sign_matches_it_literally`: search for `50%` and find only the ticket that contains `50%`. With full-text search, `%` is punctuation, not a word, so it is no longer searched for. The question the test should ask has changed: *what does a search made only of wildcards do?* It finds nothing, instead of everything. Replace the test in `TicketTests.cs`:

```csharp
// tests/Yasda.Integration.Tests/TicketTests.cs (replaces A_search_for_a_percent_sign_matches_it_literally)
    [Fact]
    public async Task A_search_of_only_wildcards_finds_nothing_instead_of_everything()
    {
        var requester = await factory.ClientFor("requester@yasda.local");
        await FileOne(requester, $"Wildcard {Guid.NewGuid():N}");
        var agent = await factory.ClientFor("agent@yasda.local");

        var percent = await agent.GetFromJsonAsync<QueuePage>("/api/tickets?search=" + Uri.EscapeDataString("%"));
        var underscore = await agent.GetFromJsonAsync<QueuePage>("/api/tickets?search=_");

        percent!.Items.Should().BeEmpty();
        underscore!.Items.Should().BeEmpty();
    }
```

**The "nothing in `public`" test learns about extensions.** Lesson 05 wrote a test that says nothing of ours lands in the `public` schema, and lesson 08 taught it to check functions as well as tables. `CREATE EXTENSION unaccent WITH SCHEMA public` puts the extension's own functions in `public`, and the test sees them. They are not ours, and PostgreSQL records that they belong to an extension in `pg_depend`, with the dependency type `e`. The test now skips those:

```csharp
// tests/Yasda.Integration.Tests/DatabaseTests.cs (changed, in the test of lesson 05 that checks the public schema)
        var functions = await Column(
            """
            SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'public'
              AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.objid = p.oid AND d.deptype = 'e')
            """);

        tables.Should().BeEmpty();
        functions.Should().BeEmpty("read functions are schema-qualified in their definition (the unaccent extension's own are not ours)");
```

Notice what that test is still guarding: a function of *ours* created without its schema name would land in `public`, and it would be found here. The exception only waves through functions an extension owns.

## Let's run it!

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
dotnet run --project src/Yasda.Api
```

Sign in as `requester@yasda.local` and open "New ticket". In the Subject type `printer is jammed` and press Tab. If the knowledge base has a published Public article about printers, a heading "These articles may answer your question" appears with its title and summary, and the link opens it. Type nonsense instead (`xqzvbn`) and the heading never appears.

Now sign in as `agent@yasda.local`, file a ticket with the subject "Peña can't sign in", and in the queue search for `pena`. The ticket is found, accent and all. Search for a word that only appears in one of its replies: still found. Finally, in the ticket's page, the section "Articles that may help" appears for the agent, and includes Internal articles that the requester never sees.

## Let's check!

1. Why does `ILIKE '%word%'` get slower as the table grows, and what makes the GIN index fast?
2. Why do we use the `simple` configuration and not `english`?
3. Why can the index not be built on `unaccent(...)` directly, and what do we do about it?
4. Why do we rebuild a `tsquery` from words instead of pasting what the person typed?
5. What does `ForTsQuery("pri jam")` return, and how is `ForAnyWord("pri jam")` different?
6. What stops a requester from finding a ticket by a word in an agent's internal note?
7. Why does a search for only `%` find nothing, now that `p_search` is not null?
8. Why does `search_tickets` need a migration that drops the old function, and not just `CREATE OR REPLACE`?
9. Why do suggestions use "any word may match" while search uses "every word must match"?
10. Why does the new-ticket page keep a second field, `_suggestFor`, instead of passing `_subject` to the component?
11. Why did `Nothing_of_ours_lands_in_the_public_schema` need to change, and what is it still protecting?

And that's where this lesson ends. A search finds "Printers" from "pri", "Peña" from "pena", and a word that was only said in a reply, and it never shows a requester what is meant for staff. A person writing a ticket is shown the answer before they send it. Next time, we give the knowledge base the three things it was missing: tags, "Was this helpful?" votes, and a date after which an article needs a second look. Good luck, developer!

---

← [Lesson 28 — Attachments: files on tickets, stored and served safely](28-attachments.md) · Next: [Lesson 30 — Knowledge base extras: tags, "Was this helpful?" and articles that fall due](30-kb-extras.md) →
