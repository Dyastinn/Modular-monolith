# Glossary — Every Term in Plain English

Keep this open while you read the lessons. Terms are grouped by topic, so related ideas sit together. Each
one has a plain meaning, the lesson where it first appears (in brackets), and sometimes an everyday picture
to hold on to. The glossary grows with the course: each lesson's new words arrive with the lesson.

---

## Your tools

**SDK** (01)
*Software development kit.* For .NET, the `dotnet` command plus the compiler and runtime: everything needed
to create, build, test and run an app.

**Package manager** (01)
A program that installs other programs with one command and keeps them up to date: **winget** on Windows,
**Homebrew** on macOS, **dnf** on Fedora, **apt** on Ubuntu.

**Terminal** (01)
The window where you type commands. This course uses Bash: **Git Bash** on Windows, Terminal on macOS and
Linux.

**PATH** (01)
The list of folders a terminal searches for programs. It's read when the terminal opens, which is why a
freshly installed tool needs a new terminal.

**Git** (01)
Keeps every saved version of your code. A **commit** is one saved version, with a message saying what
changed. A **repository** is a folder whose history Git keeps.

**NuGet package** (01)
A library someone published for .NET, downloaded by `dotnet` when a project asks for it.

**Central package management** (01)
Each project says *which* packages it uses; one file, `Directory.Packages.props`, says *which version*.

## The big architecture words

**Monolith** (01)
One program you deploy and run, as opposed to many separate services talking over a network.

**Modular monolith** (01)
One program, split inside into modules with real walls between them. *An island with one service window.*

**Module** (01)
One area of the business with its own code and its own data: Tickets, Sla, Knowledge, Identity. Everything
inside is `internal`.

**Microservices** (01)
Each area as its own program, talking over the network. Real walls, but every call between areas can fail
on the way.

**Vertical slice architecture** (01)
One folder per feature, holding everything that feature needs. *The taco drawer.*

**BuildingBlocks** (01)
The shared project every module may use: base classes and small interfaces.

**Infrastructure** (01)
The shared project holding the real implementations (database connection, current user). Only the host
references it.

**Host** (01)
The one program that runs: `Yasda.Api`. It plugs the modules in and serves the browser app.

**Dependency injection** (01)
Classes ask for what they need in their constructor, and the app hands it to them from its list of services
(`IServiceCollection`).

**Feature** (03)
One thing the product can do, in its own folder: a handler file and an endpoint file. *One drawer in the taco
drawer.*

**Handler** (03)
A plain class with one `HandleAsync` method that does a feature's work. It knows nothing about HTTP.

**Endpoint** (03)
The HTTP part of a feature: it turns a request into a message for the handler and the answer back into HTTP.

**Command / Query** (03)
The two kinds of message to a handler. A command changes something; a query only reads. Together:
**CQRS-lite**.

**Validator** (03)
A class (FluentValidation) that says what a well-formed request looks like. It runs before the endpoint, and a
bad request is answered `400 Bad Request`.

**Endpoint filter** (03)
Code ASP.NET Core runs before (and after) an endpoint. We set one on the whole `/api` group to run every
validator.

**Problem details** (03)
The standard JSON shape (RFC 9457) of an HTTP error: a title, a status, a detail and, for validation, the
messages grouped by field.

**Mediator** (03)
A library that sits between an endpoint and its handler. We don't use one: the endpoint calls its handler
directly.

**`internal`** (03)
A C# keyword: visible only inside the project. Everything in a module is `internal` except its entry class.

**Architecture test** (03)
A test that reads the compiled assemblies and fails when a structural rule breaks: an extra `public` class, a
forbidden reference, a folder named after a technical layer.

## The domain

**Domain** (04)
The business rules, as plain C# with no database and no web code. In Tickets: the `Ticket`, its messages, its
statuses and its error codes.

**Entity** (04)
Something with an identity that stays the same while its data changes. Ticket #7 is still #7 after it changes
hands.

**Value object** (04)
Defined only by its value, never changed. *Any ₱1,000 bill is as good as any other.* `TicketId(7)` equals any
other `TicketId(7)`.

**Aggregate / aggregate root** (04)
A group of objects changed as one unit, with one root the outside world talks to. A ticket and its messages.

**Typed id** (04)
A small struct (`TicketId`, `UserId`) used instead of a plain `long`, so the compiler refuses a mix-up.

**State machine** (04)
The allowed moves between statuses (New → Open → Resolved → Closed). Each action lists the statuses it allows.

**Domain exception** (04)
How a business rule says no: it carries an error code and becomes HTTP 422 (lesson 07).

**Error code** (04)
A stable name for one kind of refusal, such as `TICKETS-0007`, with a title and a fix. Never renumbered or
reused.

**Property-based test** (04)
A test that states a rule that must always hold and checks it against hundreds of generated inputs (FsCheck).

## The database

**PostgreSQL** (05)
The free, open-source database server this product stores everything in. Version 16 or newer.

**Schema** (05)
A named folder of tables inside one PostgreSQL database. Each module owns one, named after itself (`tickets`).

**EF Core** (05)
Entity Framework Core, Microsoft's library that saves and loads objects. Used for every write.

**DbContext** (05)
EF Core's main class: one instance is one conversation with the database, holding change tracking and a
`DbSet` per kind of thing.

**Change tracking** (05)
EF Core remembering every object it loaded, so on save it writes only what changed.

**Migration** (05)
A small file of C# that changes the schema (create this table, add that column), applied once and recorded in a
history table. Never edited after it has shipped.

**Check constraint** (05)
A rule the database itself enforces on a column, such as "status is one of these six names".

**Seed data** (05)
Sample rows added in development so there is something to click through. Idempotent: running it again adds
nothing.

**Idempotent** (05)
Doing it twice has the same result as doing it once.

**Connection string** (05)
The text that says which server, database and login to use. Configuration, never code.

**Collection** (05)
xUnit's way to say "these test classes share one fixture and run one after the other".

## Sign-in and security

**ASP.NET Core Identity** (06)
The library that ships with .NET for users, roles, password hashing, lockout and sign-in cookies. We never write
those ourselves.

**Authentication / authorization** (06)
Authentication asks "who are you?"; authorization asks "may you do this?". `UseAuthentication` and
`UseAuthorization`, in that order.

**Role** (06)
A name for what an account may do: `Admin`, `TeamLead`, `Agent`, `KbEditor`, `Requester`. Every account has exactly
one.

**Claim** (06)
One fact about the signed-in person (their id, name or role) carried in the cookie.

**Cookie** (06)
A small value the server asks the browser to keep and send back with every request. Ours is `HttpOnly` and
`SameSite=Strict`.

**Lockout** (06)
After five wrong passwords an account refuses all sign-ins for 15 minutes.

**Open redirect** (06)
A page that sends people wherever a link tells it to, including to another site. Prevented by only accepting
addresses inside the app.

**ICurrentUser** (06)
How a handler asks who is calling, without touching HTTP.

**Playwright** (06)
A library that drives a real browser for tests: it finds things by role and name and waits for what should appear.

**Browser context** (06)
One person's own browser session: their own cookies, like their own computer.

## Modules talking, and errors

**Contracts project** (07)
A module's service window: a small public project of interfaces and plain data that other modules may call. It
references only BuildingBlocks.

**Exception handler** (07)
The one class that turns whatever was thrown into a problem response: a `DomainException` becomes a 422 with its code.

**Catalog (error catalog)** (07)
The list of error codes a module can answer with, each with a title and a fix. The host serves all of them.

**OpenAPI** (07)
A standard JSON document that describes every address and answer of an API, generated from the endpoints.

**Status line** (07)
The place beside a page's title where what just happened, or what went wrong, is shown. An error carries its code.

**ApiClient** (07)
The browser app's one way of calling the API, so every page handles failures, busy state and an ended session alike.

**Extension method** (06)
A method you call on a type as if it belonged to it, written in a static class with `this` on the first parameter.

## Reading data

**Dapper** (08)
A tiny library that runs SQL and maps each row to a C# record. We use it for every read; EF Core for every write.

**SQL function** (08)
A named query stored in a PostgreSQL schema (`tickets.search_tickets(...)`), called with parameters. In PostgreSQL a
function can return rows; a "procedure" can't.

**SQL injection** (08)
Request text becoming part of a SQL statement, so the sender controls the database. Prevented by parameters and an allow-list.

**Allow-list** (08)
The fixed list of values a request may use (the sortable columns), checked before anything runs.

**CQRS-lite** (03, 08)
A command changes something; a query only reads. Here they even use different libraries.

**Query string** (08)
The `?status=Open&page=2` part of an address. A list's filters, sort and page live there.

**Embedded resource** (08)
A file compiled into an assembly, so a migration can read it from the module itself.

## Two people at once

**Race condition** (09)
A bug where the result depends on who gets there first. Two agents both see a ticket nobody has, and both take it.

**Row version** (09)
A value the database changes every time a row changes. A save that says "only if it's still the version I saw" can tell
that someone else got there first. In PostgreSQL it is the hidden `xmin` column.

**Optimistic concurrency** (09)
Letting everyone read freely, and catching the conflict when they save. The loser gets an exception and a `409`.

**Shadow property** (09)
A column EF Core keeps track of without a field in the C# class, so the domain stays free of database details.

**Conflict (409)** (09)
The answer to "someone else changed this first". Show the message, then show the thing as it is now.

**Internal note** (11)
A message on a ticket that only staff can read. It is stored in the same conversation as a reply, with `IsInternal` set, and
the query leaves it out for a requester.

**Child row** (11)
A row that belongs to another, such as a ticket's message. Saving a new one doesn't touch the parent's row, so the parent's row
version isn't checked unless something else about the parent changes too.

## The browser app

**Blazor Web App** (01)
Microsoft's shape for a .NET web app: the server sends the page, and the screens inside it run where you
choose.

**WebAssembly** (01)
A way for browsers to run compiled code. Blazor uses it to run .NET, and our C#, inside the browser.

**Render mode** (01)
Where a screen runs. Ours is interactive WebAssembly: in the browser.

**Prerendering** (01)
The server drawing a screen first, before the browser takes over. Switched off here, because our screens are
API data the server would fetch twice.

**Router** (01)
Reads the address and shows the page whose `@page` line matches.

**Layout** (01)
The frame around every page. The WebForms master page.

**Landmark** (01)
An HTML element that says what part of the page it is (`<header>`, `<nav>`, `<main>`), so screen readers and
tests can jump straight to it.

**Custom property** (01)
A named value in CSS (`--link: #0069C2`), used elsewhere as `var(--link)`. Our whole look is a handful of
them.

**SVG** (01)
A picture written as text. Sharp at any size, tiny to download. Our logo.

**Static assets** (01)
The files the server sends unchanged: the app itself, `app.css`, the logo. `MapStaticAssets` serves them,
compressed and cached.

**Fingerprint** (01)
A short code in a file's name (`app.tl0z91yx0a.css`) that changes whenever the file does, so a browser never
uses an old copy.

**Inline confirmation** (10)
Asking "are you sure?" on the page itself, with a sentence naming the consequence and buttons that say what they do
("Cancel ticket" / "Not yet"), instead of a pop-up dialog.

## Testing

**Test** (02)
A check written down once and run forever.

**Arrange, Act, Assert** (02)
The three parts of a test: get ready, do the one thing, check what happened.

**Unit test** (02)
Tests one rule or class alone. No server, no database. *One bolt, on the bench.*

**Integration test** (02)
Tests the real API, started in memory, with real requests. *The engine, on a stand.*

**End-to-end test** (02)
A real browser clicking through the real app. *A test drive.*

**Test pyramid** (02)
Many fast unit tests, fewer integration tests, a few end-to-end tests.

**Fact / Theory** (02)
In xUnit, a `[Fact]` is one test; a `[Theory]` is one test run with several sets of inputs (`[InlineData]`).

**Fixture** (02)
Something expensive that several tests share, created once: for us, the started app.

**WebApplicationFactory** (02)
Starts our real app inside the test process, with no port, and hands out clients wired straight to it.

**Microsoft.Testing.Platform** (02)
The test runner .NET 10 uses; `global.json` tells `dotnet test` to use it.

**Edge case** (02)
An input at the border of what's allowed: empty, at the limit, twice, at the same instant.

**Regression test** (02)
A test run again after every change; in the narrow sense, one written after a bug so the bug can't come
back.

**Smoke test** (02)
A few quick checks that the app starts and its front page loads.

**Coverage** (12)
The share of your code's lines that ran while the tests ran. It shows what no test touches, not whether the tests that ran
check anything.

**Mutation testing, mutant, killed, survived** (12)
A tool changes your code in small ways, one at a time (`>` to `>=`, a line removed), and runs the tests on each changed copy,
a **mutant**. A mutant a test catches is **killed**; one every test passes is **survived**, a bug your tests would miss. The
share killed is the **mutation score**.

**Continuous integration (CI)** (12)
A server that builds and tests every change as soon as it's pushed. *Your machine says "it works for me"; CI says "it works
for anyone".*

---

## Containers

**Container image** (12)
A program plus everything it needs to run, frozen into one file. `postgres:18` is PostgreSQL 18, ready to start. *A shipping
container packed at the factory.*

**Container** (12)
A running copy of an image, isolated from the rest of the machine. Start it, use it, throw it away.

**Registry** (12)
A library of images. `docker.io/library/postgres:18` is the Docker Hub registry's official `postgres` image, version 18.

**Volume** (12)
Storage that lives outside a container, so the data survives when the container is removed.

**Podman** (12)
Runs containers: free (Apache-2.0), rootless, no background service. It runs the same OCI images as Docker.

**Rootless** (12)
A container started with only your own user's rights, so something that escapes it can do no more than you could.

**OCI** (12)
The standard that image formats follow. Because of it, an image built with Podman runs on Docker, and the other way round.

**Testcontainers** (12)
A library that starts a container from inside a test, waits until it's ready, hands over its address and removes it when the
tests end.

**Ryuk** (12)
Testcontainers' cleaner container: it removes the test containers even if the test run crashes.

**GitHub Actions, workflow** (12)
GitHub's servers running a list of steps (a **workflow**, a YAML file in `.github/workflows`) whenever something happens in the
repository, such as a push.

---

## Events and the outbox

**Domain event** (13)
A fact a module's domain records in its own words ("ticket created"). Saved in the same transaction as the change, `internal` to its module.

**Integration event** (13)
The public form of an event: plain data in a `.Contracts` project, which other modules listen to.

**Transactional outbox** (13)
A table in each module where events are saved in the same transaction as the change that raised them. *The mailbox: the aggregate writes the letter.*

**Dispatcher** (13)
The background service that reads the outbox after the commit and delivers each event to its handlers. *The post office.*

**At least once** (13)
The guarantee that an event is delivered one or more times, never zero. The price: a handler may see it twice.

**Idempotent** (13)
Safe to run twice: the second run leaves the same result as the first.

**Parked message** (13)
An outbox message given up on after ten failed deliveries, left in the table with its error for a person to look at.

**Dual write** (13)
Changing two things (a database and another module) with no transaction around both, so a crash can leave one done and not the other.

**Sequence** (13)
PostgreSQL's own counter. `nextval` takes the next number, so a ticket's number is known before it is saved.

**Partial index** (13)
An index of only the rows that match a condition, such as the outbox rows still waiting.

**SLA, SLA clock, SLA policy** (13)
A service level agreement: how long a team has to answer and to resolve a ticket. The **clock** holds one ticket's two deadlines; the **policy** is the row that says how long each priority gets.

**FakeTimeProvider** (13)
A clock a test controls: set it, move it, by hand.

**Eventual consistency** (14)
A copy that catches up a moment after the original changes, like Tickets' copy of the deadlines.

**Event version** (14)
A counter on an event so a receiver can ignore an older answer that arrives after a newer one.

---

## Observability

**Log, metric, trace** (15)
A **log** is a line about one thing that happened. A **metric** is a number over time. A **trace** is one request's path as a tree of timed steps.

**Span** (15)
One timed step inside a trace: the request, a database command, a delivery.

**OpenTelemetry (OTLP)** (15)
The open standard for producing traces, metrics and logs, and its protocol (OTLP). The app sends to one endpoint; any tool can listen.

**Counter, gauge** (15)
A **counter** only goes up (messages delivered). A **gauge** goes up and down and is read when metrics are collected (messages waiting).

**traceparent** (15)
The W3C text that carries a trace id and span id. Saved in the outbox row, it lets a delivery join the trace of the request that caused it.

**Liveness, readiness, degraded** (15)
**Liveness**: is the process running? **Readiness**: can it do its job now? **Degraded**: working, but something needs a person.

**Aspire dashboard** (15)
A development-only page that shows traces, logs and metrics as you use the app. MIT-licensed, never deployed.

---

## Accounts and signing in

**Security stamp** (16)
A value on an account; when it changes, every cookie and token the person holds stops working. How an admin ends someone's sessions.

**Temporary password** (16)
A password an admin chooses for a new or reset account. The account is marked "must change password", and the person can't use the app until they pick their own.

**Sign-in log** (16)
One row for every password sign-in attempt, successful or not, never changed afterwards. It answers "who tried to get in?".

**Lockout** (16)
Identity's rule that five wrong passwords block an account for fifteen minutes.

**SignInManager** (16)
Identity's class that checks a password and starts a session. We hook two of its methods and leave the rest alone.

**MailKit** (16)
A library (MIT) that speaks SMTP, used to send the password mail.

---

## Teams

**Team** (17)
An aggregate in Identity: a name, an active flag, its members and a notify mode.

**Notify mode** (17)
Who is told about work nobody has taken: the team leads only, the leads plus selected members, or everyone in the team.

**Owned collection** (17)
Rows that belong to an aggregate and can only be changed through it, like a team's members.

**Service window** (17)
The one public interface a module offers others in its Contracts project. For teams, `ITeamDirectory`.

---

## Routing

**Category** (18)
A kind of request ("Hardware", "Access") that knows which team answers. A ticket filed with a category copies its routing.

**Routing** (18)
Setting a ticket's category and team. A team lead can change it; an owner outside the new team loses the ticket.

**Unrouted ticket** (18)
A ticket with no team ("Not sure", or a category with no team), left for a team lead to sort. Its new-work mail goes to every team lead.

**Array parameter** (18)
A list passed to a SQL function as one PostgreSQL `bigint[]`, not as separate values.

---

## Email

**Mail queue** (19)
A table of mail waiting to be sent, written by a handler in the post office and read by a separate background service.

**Mail sender** (19)
The background service that sends queued mail, retries failures, and gives up on a mail after ten tries.

**Mail key** (19)
The unique name of one mail (`kind:eventId:userId`). Queueing the same key twice does nothing.

**SMTP** (19)
The protocol mail servers speak. `SmtpMailer` is the one class that uses it.


---

## Knowledge base

**Working copy** (20)
The text of an article that editors change. It is never what readers see. Picture it as the desk.

**Article version** (20)
A numbered copy of an article, made each time it is published. A version never changes. Readers see the newest one. Picture it as the wall.

**Review** (20)
The steps an article takes before readers see it: draft, in review, published. A KbEditor or Admin decides.

**Four-eyes rule** (20)
The person who last changed an article's text can't publish it, unless they are an Admin. A second person always looks.

**Edit list** (20)
The people who may edit one article without being its author, put there by the author, a team lead of the author's team, a KbEditor or an Admin.

**Audit trail** (20)
A line for every step taken on an article: who, what and when. The article writes it in the same save as the change, and it is never edited.

**Archive** (20)
Taking an article away from readers without destroying it. Its versions stay, and restoring it brings it back as a draft.

**Internal article** (21)
An article only staff can read. A requester gets a 404 for it, never a 403.

**View count** (21)
How many times an article was read on one day: one number per article per day, with no person in it.

**Popular articles** (21)
The five most read articles of the last 30 days that the reader may see.

---

## Business time

**Business calendar** (22)
The class that counts only open time. It answers "what moment is this much open time after that start?" and "how much open time lies between two moments?", and it knows nothing about databases or clocks.

**Open time** (22)
The hours an organization is open: the weekdays' opening and closing times, minus holidays. A deadline "in 4 hours" means four hours of open time.

**Work calendar** (22)
The business calendar's data: the time zone, the hours of each weekday and the holidays, stored in three tables an Admin edits.

**Company zone** (22)
The organization's time zone, held in memory and replaced when an Admin saves the calendar. It decides what "today" means in the app.

**Holiday list** (23)
A ready-made list of a country's holidays that an Admin loads into the calendar in one click. It holds only the holidays proclaimed for the years it covers.

**CSV import** (23)
Adding many holidays from a pasted file of `date,name` lines. One unreadable line refuses the whole file.

**Recalculation** (24)
Working every running clock's due times out again from its start, because the calendar or a policy changed. A finished target keeps its due time.

**Pause** (24)
A ticket waiting on the requester stops its SLA clock. The open time it was paused is added to the deadlines when the wait ends.

**Scheduler** (25)
A background service that wakes up on an interval and does the work that has come due. The SLA scheduler finds clocks to warn or breach.

**Breach** (25)
A deadline that passed without its target being met. The SLA scheduler announces each breach once per target.

**Skip locked** (25)
A PostgreSQL option that makes a query pass over rows another transaction holds locked, so two workers never take the same row.

**Automatic rule** (26)
A routine job an Admin switches on by giving it a number of days: close resolved tickets, remind a silent requester, cancel a ticket nobody answered. A rule with no number is off.

**Cancelled automatically** (26)
A ticket the requester never answered. Its status is Cancelled, not Closed or Resolved, and it is not counted as a resolution.

**Category policy** (27)
Different SLA numbers for one priority of one category. Tickets of that category and priority use them instead of the installation's policy.



## Attachments

**Antiforgery token** (28)
A secret a page must send back to prove a request came from our own page, not from a page on another site. ASP.NET Core demands one for form posts. Our JSON and raw-file endpoints need none, because another site cannot send those content types.

**ClamAV** (28)
A free, open-source virus scanner. Its daemon, `clamd`, listens on a port and scans what it is sent. YASDA talks to it over TCP and runs it as a separate container (it is GPL-licensed; ours is MIT).

**CORS preflight** (28)
The question a browser asks a server before it lets a page on another site send certain requests (such as JSON): "do you allow this?" Our API says no to every other site, so those requests never go out.

**File signature** (28)
The first bytes of a file, fixed by its format. A PNG begins `89 50 4E 47`, a PDF begins `%PDF-`. Also called magic bytes. `FileSniffer` reads them to decide what a file really is.

**Internal file** (28)
An attachment a staff member marks as for staff only. A requester never sees it, in the ticket or by its address.

**Path traversal** (28)
Tricking a server into using a file path outside the folder it meant, with a name like `../../appsettings.json`. We stop it by never using a person's file name as a path.

**Stored name** (28)
The generated `Guid` a file is saved under. It tells nothing about the file. The person's own file name is kept only as text in the database.


## Search

**GIN index** (29)
An index that lists, for each word, the rows that contain it, like the index at the back of a book. It makes full-text search fast. The name is Generalized Inverted Index.

**IMMUTABLE** (29)
A promise about a SQL function: the same input always gives the same answer. PostgreSQL only builds an index on an expression made of immutable functions.

**Prefix match** (29)
A word that matches any word starting with it. `pri:*` finds "printer" and "prices". Every word a person types in a search matches as a prefix.

**`ts_rank`** (29)
A PostgreSQL function that scores how well a text matches a query. Words weighted `A` count more than `B`, `B` more than `C`. We use it to put an article with the word in its title above one with it in the body.

**`tsquery`** (29)
A question about words, with its own syntax: `&` and, `|` or, `!` not, `:*` prefix. `SearchText` builds one from the words a person typed, never from their characters.

**`tsvector`** (29)
A document turned into its words and their positions, ready to be searched. `to_tsvector('simple', 'Printer is jammed')` is `'is':2 'jammed':3 'printer':1`.

**`unaccent`** (29)
A PostgreSQL extension that strips accents, so "Peña" and "Pena" match each other. It is one of the contrib extras, and a trusted extension, so a migration can create it without a superuser.


## Knowledge base extras

**ON CONFLICT DO UPDATE** (30)
Part of an `INSERT` that says what to do when the row's key already exists: update it instead of failing. It makes "write if new, replace if not" one atomic statement, so two requests at once cannot make two rows. Also called an upsert.

**Review date** (30)
When someone last confirmed an article is still right: set by publishing, or by an editor marking it reviewed. Whether it is due for another look is worked out when it is read, from this date and the Admin's setting.

**Tag** (30)
A short lowercase word (letters, digits and hyphens) that groups articles, such as `vpn` or `new-hire`. Stored as an array on the article and copied onto each published version.

**Type handler** (30)
A small class that tells Dapper how to read and write one type that it does not know on its own, such as a PostgreSQL `text[]` as a `string[]`.

**`unnest`** (30)
A PostgreSQL function that turns an array into one row per element. We use it to count how many articles carry each tag.

**Vote** (30)
A reader's "yes" or "no" to "Was this helpful?" for one article. One per person and article, and a changed mind replaces it. Staff see only the totals.


## Reports

**90th percentile** (31)
The time that nine in ten tickets beat. With the median it shows the typical ticket and the slow ones, which an average hides.

**Byte order mark** (31)
Three bytes (`EF BB BF`) at the start of a UTF-8 file. Excel needs them to show accents such as the ñ in "Peña" correctly when it opens a CSV.

**CSV injection** (31)
A cell that begins with `=`, `+`, `-` or `@` runs as a formula when a spreadsheet opens it. Because a stranger typed the text, the file's writer makes such a cell plain text with a leading apostrophe.

**Elapsed minutes** (31)
How much open time a target really took, with the paused time taken out, in whole minutes. Sla works it out when a target stops, and sends it to Tickets in `DeadlinesChanged`.

**Median** (31)
The middle value: half the tickets were faster, half slower. In PostgreSQL, `percentile_cont(0.5)`.

**Measured, met** (31)
In the SLA compliance report, a ticket is measured when its target has finished, and met when it finished in time. A ticket nobody has answered yet is counted but not measured.

**`ReportRange`** (31)
The two UTC moments a report compares with, made from calendar days in the company's time zone. The end is exclusive.


## Security and privacy

**Clickjacking** (32)
Tricking a person into clicking something they cannot see, by showing our page inside a frame on another site. `X-Frame-Options: DENY` and `frame-ancestors 'none'` forbid framing.

**Content-Security-Policy (CSP)** (32)
A header listing what a page may load and run: scripts only from our own files, no inline scripts, no frames. Even if an attacker gets a `<script>` into a page, the browser refuses to run it.

**CORS** (32)
Cross-Origin Resource Sharing. By default a browser lets a page call only its own site. A server can allow other origins by answering a preflight question with permission. Ours allows none.

**Data minimization** (32)
Not keeping personal data longer than you need it. Our retention rule deletes closed tickets, with their files, after a number of days an Admin chooses.

**Encrypted at rest** (32)
Stored in a form that is useless without a key kept elsewhere. Our sign-in keys are encrypted with a certificate, so a copy of the database alone cannot forge a sign-in.

**HSTS** (32)
HTTP Strict Transport Security. A header that makes a browser use only HTTPS for a site for a set time, here a year.

**PKCS#12 (`.pfx`)** (32)
A file holding a certificate together with its private key, protected by a password. The server loads one to encrypt the sign-in keys.

**Rate limit** (32)
A budget of requests per minute, after which the answer is 429. We keep a generous one per person and a strict one per address for sign-in.

**Retention** (32)
The rule for how long data is kept. By default closed tickets are kept forever; an Admin may set a number of days after which they are deleted.


## Deployment

**Bundle (migration bundle)** (33)
An executable EF Core builds from a module's migrations. Given a connection string, it applies every migration that database has not had yet. We run one per module, before the app starts.

**Compose** (33)
A file that describes several containers and how they connect, so one command (`podman compose up`) starts the whole system. `podman compose` hands the file to a separate compose provider such as `podman-compose`.

**Image and layer** (33)
An image is a program with everything it needs, frozen into a file. It is built in layers, and an unchanged layer is reused from the cache, which is why the Dockerfile restores packages before it copies the source.

**Least privilege** (33)
Giving a piece of software only the power it needs. The app's database login can read and write rows, and cannot create, alter or drop anything.

**Multi-stage build** (33)
A Dockerfile that builds in one environment (with the compiler) and ships from another, smaller one (only the runtime). Ours makes two images, `app` and `migrate`, from one build.

**Profile** (33)
A Compose service that starts only when asked for. The ClamAV scanner is one: `--profile clamav`.

**Reverse proxy** (33)
A server in front of the app that takes requests from the internet and passes them on. Caddy is ours: it speaks HTTPS to the world and plain HTTP to the app, and gets its own certificates.

**SELinux** (33)
A security layer on Fedora and RHEL that stops a container reading a host file unless the file is labeled for it. The `,z` on a mounted file asks Podman to label it.

**Volume** (33)
Storage that outlives a container. The database, the attachments, Caddy's certificates and ClamAV's signatures each live in one. `podman compose down -v` deletes them.


## Done

**Definition of done** (34)
A short list of promises, each of which a test can fail: clocks that survive a restart, isolation between requesters, safe attachments, no lost events, security, observability, an install and restore from the documents, and encrypted sign-in keys.

**First-day checklist** (34)
The ordered list an administrator follows on a new installation: secrets, first start, teaching it the organization, and making it safe to depend on (backups copied off the server and a restore tried).

**Bearer token** (32)
A long text a client sends in an `Authorization` header instead of a cookie. Whoever holds it is that person until it expires, so ours lives fifteen minutes. A refresh token, kept for seven days, trades for a new one.
