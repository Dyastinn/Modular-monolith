# Answer Key — Every "Let's check!" Question

These are model answers, not the only right ones. If you said the same thing in your own words, you're
fine. What matters is whether you named the *reason*, because in this course the reason is the lesson.

Try each question first, out loud or on paper, and only then come here. Getting an answer wrong and then
seeing why plants it far deeper than reading the right one. Look first, and you get the warm feeling of
understanding without the understanding.

The course grows with the product, so this page grows with it: each lesson's answers arrive with the lesson.

**Jump to:** [01](#lesson-01--solution-setup) · [02](#lesson-02--testing) · [03](#lesson-03--features) · [04](#lesson-04--the-domain-model) · [05](#lesson-05--the-database) · [06](#lesson-06--sign-in) · [07](#lesson-07--file-a-ticket) · [08](#lesson-08--queues) · [09](#lesson-09--take-a-ticket) · [10](#lesson-10--the-tickets-life)

---

## Lesson 01 — Solution setup

**1. Why doesn't `Yasda.Modules.Tickets` reference `Yasda.Shared.Infrastructure`? What could go wrong if it did?**
Infrastructure holds the real implementations: the PostgreSQL connection, the code that reads the user from
the HTTP request. Without the reference, Tickets physically can't reach a connection string or `HttpContext`;
it only sees the small interfaces in BuildingBlocks. With it, a handler could grab the raw request or open
its own connection, and every module would be tied to those details.

**2. You add a sixth shared project, and every module references it. What does that new project boundary
enforce?**
Nothing. A project boundary exists to make something a compile error. If every module may reference it, it
forbids nothing, and it should have been a folder in BuildingBlocks.

**3. How many files change when you upgrade a package the whole solution uses?**
One: `Directory.Packages.props`. Every project takes its version from there.

**4. Why vertical slices instead of `Controllers`, `Services` and `Repositories` folders?**
Because a change is almost always about one feature. With slices, everything for "file a ticket" sits in one
folder, like one drawer holding everything for tacos. With technical folders, one feature is spread over four
places, and shared "services" quietly tie features together.

**5. Why Blazor WebAssembly, and what does it cost on the first visit?**
One language and toolchain for the whole product, C# in the browser talking to our own API, and a server
that only answers API calls instead of holding a live connection per browser. The cost: the first visit
downloads the .NET runtime and the app, a few megabytes, so it takes a second or two to start. After that
it's cached.

**6. Why does the API live under `/api`, and what does `GET /api/typo` answer?**
The app wants page addresses like `/tickets` for itself, and the API wants addresses for data; one prefix
keeps them apart. `GET /api/typo` hits the API group's own fallback and answers 404, never the app's HTML.

**7. Why does YASDA use no component library, and what do we pay for that?**
DESIGN.md's look is plain HTML: if HTML has an element for something, we use that element. A component
library would bring its own designer's look, which we'd spend our time undoing, and a major version that
moves things on every upgrade. Without one, there's nothing to upgrade but .NET, and every page reads in order
with the CSS off. The price: what HTML doesn't have, like a sortable table or a status line, we write
ourselves, once.

**8. `dotnet --version` says "command not found" right after installing it. What's the most likely reason?**
The terminal was opened before the install. A terminal reads the list of program folders (the `PATH`) when it
starts, so it doesn't know about anything installed later. Close it and open a new one.

## Lesson 02 — Testing

**1. What are the three parts of a test, and what does each one do?**
Arrange gets everything ready (a client, a ticket, a user). Act does the one thing being tested. Assert
checks what happened. One act per test, so a failure points at one behavior.

**2. Why do we break the code on purpose after writing a test?**
A test that has never failed might not be able to fail: it could check the wrong thing, or nothing. Seeing it
go red when the code breaks, and green when it's fixed, is the only proof it guards what its name says.

**3. What does `WebApplicationFactory` do, and why doesn't it need a port?**
It runs our real `Program.cs` inside the test process, with an in-memory server instead of a network
listener. `CreateClient()` returns an `HttpClient` wired straight to that server, so requests go through the
real middleware and routing without touching the network.

**4. When would you write a `[Theory]` instead of a `[Fact]`?**
When the same check should hold for several inputs: every HTTP method, every boundary value. One theory with
`[InlineData]` rows instead of copies of one test, and each row reported on its own.

**5. Pick three rows of the edge-case checklist and give an example of each for a ticket.**
For example: *nothing*, a ticket with an empty or whitespace-only subject; *twice*, two agents clicking "Take"
on the same ticket; *who*, a requester opening someone else's ticket (404); *when*, a reply to a ticket that
was closed a moment ago. Any three with a concrete ticket example are right.

**6. What is a regression test? Name the one in this lesson and the bug it guards against.**
Any test rerun after a change to prove nothing broke; in the narrow sense, a test written after a bug so it
can't come back. `The_apps_own_files_are_served` guards against the `ReferenceOutputAssembly="false"`
reference that once left the app without its stylesheet.

**7. Why should most tests be unit tests, and only a few drive a browser?**
Unit tests run in microseconds, never flake, and a failure names one rule. Browser tests need a running app,
take seconds each, and break for reasons unrelated to the rule (timing, layout). Test rules underneath; keep a
few browser tests for the main flows.

**8. A test files a ticket through the API and reads it back, without a browser. Which kind, and what can't it
catch?**
An integration test: the API, the handlers, the rules and the database all run for real, but no screen does.
It can't catch a bug in the page itself: a button that calls the wrong address, a status shown in the wrong
place, a form that never sends the priority. That's what the end-to-end tests are for.

## Lesson 03 — Features

**1. What does the endpoint do, what does the handler do, and what does the validator do? Why are they three
separate pieces?**
The endpoint turns HTTP into a message and the answer back into HTTP. The handler does the work and knows
nothing about HTTP. The validator says what a well-formed request looks like. Apart, the handler is tested
with `new` and a call, the validator is written once and run for every request, and the endpoint stays too
thin to hide a bug.

**2. What is the difference between a command and a query? Give one of each for a ticket.**
A command changes something; a query only reads. `CreateTicketCommand` or "take this ticket" is a command;
`GetTicketQuery` or "list the open tickets" is a query. Any pair like that is right.

**3. Why does the validation filter answer with a `400` instead of throwing an exception?**
A person leaving a box empty is an everyday event, not an exceptional one. An exception is slower, fills the
logs with noise, and the filter can answer the request directly, with the field names a form needs.

**4. Why do we use FluentValidation and not .NET 10's built-in validation?**
The built-in one only checks public classes, and our request types are `internal`. It skips them silently
and lets bad data through with a 200.

**5. You add a validator and it never seems to run, and nothing reports an error. What are the two most likely
causes?**
`AddValidatorsFromAssembly` was called without `includeInternalTypes: true`, so it skipped the internal
validator; or the `/api` group lacks `.ValidateRequests()`, so no filter runs validators at all.

**6. Why does a unit test of the validator not replace the integration test that sends an empty message?**
The unit test proves the rule is right. It can't prove the rule is *used*: that depends on module
registration and on the filter, and forgetting either leaves the unit test green while the API accepts bad
input.

**7. What does `AddScoped<PingHandler>()` do, and how do you find out you forgot one?**
It registers the handler so each HTTP request gets its own instance, injected into the endpoint. If it's
missing, the endpoint can't be built; `Every_feature_handler_is_registered` names the unregistered handler.

**8. Why may only test projects get `InternalsVisibleTo`, and what test makes sure of it?**
Any other friend (the host, another module) can then use the module's internals, which turns two islands into
one. `Internals_are_shared_only_with_tests` reads the attributes out of each module and fails on any name that
doesn't end in `Tests`.

## Lesson 04 — The domain model

**1. Why are `Ticket`'s setters private, and what test makes sure of it?**
So the only way to change a ticket is through its methods, which check the rules. A public setter would let
any caller skip them. `Domain_state_changes_only_through_its_methods` fails on any public setter in a
`.Domain` namespace.

**2. What does `Reply` do differently for a requester's answer and an agent's reply?**
A requester's answer takes a Pending ticket back to Open and reopens a Resolved one (within 7 days); a
requester can't write internal notes. An agent's public reply records the first-response time and takes a
ticket nobody has; an internal note does neither, because the requester never sees it.

**3. Why does `Ticket.Create` take the time as a parameter instead of reading the clock?**
So a test chooses exactly when things happen, with no waiting and no flaky edges. The window of 7 days is
tested to the tick because the test controls "now".

**4. What's the difference between a validator's refusal and a `DomainException`? Give a ticket example of
each.**
A validator says the request is malformed (an empty subject, an unknown priority) and answers 400 before
anything runs. A `DomainException` says a well-formed request breaks a business rule (taking a ticket Alan
already has, reopening after 8 days) and carries a `TICKETS-` code. Malformed versus not allowed.

**5. Why do ids have their own types (`TicketId`, `UserId`) and not plain `long`?**
With plain `long`s the compiler accepts a ticket's number where a person's belongs. With two types, mixing
them up doesn't compile.

**6. What does a property-based test do that an ordinary test doesn't? What did ours find?**
It states a rule that must always hold and lets FsCheck try hundreds of generated cases, including ones nobody
thought of. Ours found that an agent's reply to a New ticket opened it with nobody responsible; the fix is that
replying to an unassigned ticket takes it.

**7. A teammate wants to reuse `TICKETS-0007` for a new rule because the old one is no longer used. What do you
tell them?**
No. A published code never changes meaning and its number is never reused: someone may have written it in a
message or a log. The new rule gets the next number at the end of the list.

**8. Why must the domain not reference ASP.NET Core or EF Core, and what test says so?**
Plain C# with no database or web server is what makes every rule testable in milliseconds, and keeps the rules
from depending on how data is stored or served. `The_domain_does_not_depend_on_data_access_or_web` fails if a
domain class names such a type.

## Lesson 05 — The database

**1. Why does each module get its own schema and its own migration history?**
So a module owns its tables the way it owns its code: nobody else reads or changes them, and each module can
migrate, be tested and later be moved on its own. A shared history would tie every module's releases together.

**2. What is change tracking, and what does it cost?**
EF Core remembers every object it loaded, and on save writes only what changed. The cost is memory and time for
all that remembering, fine for writing one ticket at a time, too heavy for long lists, which is why reads move
to Dapper in lesson 08.

**3. Why do we store a ticket's status by name instead of by number?**
The table is readable in plain SQL (`'Open'`), and reordering or inserting into the C# enum later can't
silently change what old rows mean.

**4. A teammate edits `InitialCreate` to add a column. Why is that a problem, and what should they do instead?**
Any database that already ran `InitialCreate` never runs it again, so it never gets the column, and the
schemas drift apart. A shipped migration is never edited: change the map and add a new migration.

**5. What makes the seed data idempotent, and why does the app depend on that?**
It first checks whether any tickets exist and does nothing if so. The app seeds on every development startup, so
without the check each restart would add three more tickets.

**6. Why does `A_ticket_and_its_conversation_survive_a_round_trip` read in a second scope?**
A new scope is a new `DbContext` with no memory. In the same scope EF Core would hand back the very object it
just saved, and the test would pass without the database being involved at all.

**7. Why does the connection string for production come from the server's settings, not from
`appsettings.json`?**
It's a secret and it differs per installation; `appsettings.json` is committed with the code. Configuration
describes the installation, and the code doesn't.

**8. What does the check constraint on `status` protect against that the domain doesn't?**
Anything that bypasses the domain: a hand-written SQL statement, a future bug or another tool writing to the
table. The database refuses a status it doesn't know whatever wrote it.

## Lesson 06 — Sign-in

**1. Why do we keep a browser app's sign-in in an `HttpOnly` cookie instead of a token in the page's own code?**
Anything the page's code can read, a script injected into the page can read too, and anything shipped to a browser
is public. An `HttpOnly` cookie can't be read by the page's code at all; the browser just attaches it to each call.
The app learns who you are by asking `/api/auth/me`.

**2. What does lockout protect against, and what does the user experience after the fifth wrong password?**
Guessing: someone trying thousands of passwords on one account. After the fifth wrong one, the account is locked
for 15 minutes and even the right password is refused until then.

**3. Why does the API answer 401 instead of redirecting to the sign-in page?**
A client of an API (the browser app, a test, a script) wants a status it can act on. A redirect to an HTML page
would be followed silently and answer 200 with the wrong content.

**4. Why is `/auth/register` switched off, and what test proves it?**
Accounts are created by an administrator; a service desk where strangers can make accounts isn't one.
`Self_registration_is_disabled` expects a 404.

**5. What is an open redirect, and which line of `Login.razor` prevents one?**
A sign-in page that sends the person wherever `returnUrl` says, including another site, so a crafted link can
bounce a freshly signed-in person to a fake page. `stayInsideTheApp` accepts only addresses with no `//` and no `:`.

**6. Why does `_Imports.razor` carry `@attribute [Authorize]`? What happens to a new page you forget to think about?**
It makes "needs a signed-in user" the default for every page. A forgotten page is protected, not public; a public
page has to say `[AllowAnonymous]` on purpose.

**7. Why must `App.razor` and the page server be `AllowAnonymous`?**
They send the page that contains the router, and the router is what sends a signed-out person to the sign-in page.
If they asked for a sign-in, nobody could ever reach the sign-in page.

**8. Why does a browser test find a button by its role and name instead of its CSS class, and what does
`Expect(...)` do that reading a value once doesn't?**
Role and name is how a person or screen reader finds it, so a control that can't be found that way has an
accessibility bug; a CSS class can change without anyone noticing. `Expect` retries until the page shows the thing
or time runs out; reading once races the page and fails at random.

## Lesson 07 — File a ticket

**1. Why does Tickets copy the requester's name onto the ticket instead of reading it from Identity each time?**
A list of hundreds of tickets must show names without asking Identity for each one, and without a join across
schemas, which the module rules forbid. The cost: a person who is renamed keeps their old name on old tickets.

**2. What is in a Contracts project, and what may it reference? Why that last part?**
Interfaces, their data types and (later) integration events: the module's service window. It may reference only
`Yasda.Shared.BuildingBlocks`, so that two modules calling each other can never create a cycle of project
references.

**3. Which two kinds of failure are answered *without* an exception, and which kind is thrown as a
`DomainException`?**
A malformed request (the validation filter answers 400) and a missing record (the endpoint answers 404) need no
exception: they're everyday events. A well-formed request that breaks a business rule throws a `DomainException`.

**4. What does the exception handler answer for a `DomainException`, and where does the code in the answer come from?**
`422 Unprocessable Entity`, with the rule's own code, a link `/errors/{code}`, its title, the exception's message as
the detail, and a trace id. The code comes from the module's error catalog (`TicketsErrors`), through the exception.

**5. Why must the error catalog's endpoints be open to a signed-out visitor?**
The link inside an error message has to work even when the error is "your session ended". If it asked you to
sign in, the explanation would be locked behind the problem it explains.

**6. What does `Every_code_is_used_somewhere` protect the people who read the catalog from?**
Looking up an error that can't happen. A code nobody throws is a promise nobody keeps, so the test fails on one.

**7. Why does `ApiClient` disable the Send button while a change is on its way?**
`Busy` is true until the answer arrives, so a double click can't send the same ticket twice.

**8. A test needs to prove the architecture test for module references can fail. Why isn't adding a project reference enough?**
The compiler leaves a reference out of the compiled module when no code uses it, and the test reads the compiled
module. The code must use a type from the other module, such as `typeof(IdentityModule)`.

## Lesson 08 — Queues

**1. Why do reads use Dapper while writes use EF Core? Give one cost of EF Core that a list doesn't need.**
Writes need the domain's rules and change tracking, which EF Core gives. A list only needs rows shown fast. EF Core
builds a full object for every row and tracks it in memory in case it changes, which a list never does.

**2. What is SQL injection, and which two things in this lesson stop a `?sort=` from becoming one?**
Letting request text become part of a SQL statement, so whoever controls the text controls the database. The validator's
allow-list refuses any sort not on the list, and the SQL function picks the order with `CASE` from fixed names, so it never
builds an `ORDER BY` from the text.

**3. How does a requester end up seeing only their own tickets, and where is that rule written?**
The handler passes the requester's id to the SQL function, which filters on it. For staff the id is null, which means all.
The rule is in the handler's decision and the function's `WHERE` line, and tests prove it for the list and the page.

**4. Why does the API answer `404`, not `403`, for someone else's ticket?**
A 403 says the ticket exists but you may not see it. A 404 tells a stranger nothing, not even that ticket #7 exists.

**5. Why must `ValidSort` list the names *exactly*, and what would it let through if it ignored case?**
The names are the columns' JSON names, and the SQL matches them exactly. Ignoring case would let `Subject` through to
a `CASE` that doesn't know it, so the list would quietly use the default order instead of saying the request was wrong.

**6. Why does the queue keep its filters, sort and page in the address instead of in the page's fields?**
Back and Forward work, a bookmark or pasted link shows the same list, and a sort or page is just a link, with no state
to lose on reload.

**7. A teammate wants to add a "team" filter to `search_tickets`. What do they create, and what do they leave alone?**
A `tickets.search_tickets.v2.sql` with the new parameter, and a new migration that runs it. They leave the released
`.v1.sql` and its migration untouched.

**8. Why does `search_tickets` end its `ORDER BY` with `t.id DESC`?**
Two tickets can share an update time. Without a tie-breaker, the database may order them differently from one page to
the next, so a ticket could appear on two pages or on none.

## Lesson 09 — Take a ticket

**1. Why isn't "check that nobody has it, then save" enough to stop two agents taking the same ticket?**
The check and the save are two moments. Both agents can load the ticket while nobody has it, both checks pass, and the
second save quietly writes over the first. What was checked is out of date by the time of the save.

**2. What does the row version do on a save, and what does EF Core throw when it doesn't match?**
The save says "update this row only if its version is still the one I loaded". If someone changed the row in between, no
row matches, nothing is written, and EF Core throws `DbUpdateConcurrencyException`, which the API answers with `409`.

**3. Name the two ways the second agent can lose. For each, who stops them, and what do they get back?**
They loaded the ticket before the first agent saved: the row version stops them, and they get `409` with `YASDA-0003`.
They loaded it after: `Ticket.Take` sees someone has it and throws, and they get `422` with `TICKETS-0007`.

**4. We added no column for `xmin`, and the migration ran no SQL. Why?**
Every PostgreSQL row already has `xmin`, and Npgsql knows it is a system column, so it leaves the `ALTER TABLE` out. The
migration only records itself and updates the snapshot, so EF Core's pending-changes check stays quiet.

**5. Why does the race test run ten rounds and accept either of two losing answers? Why do we also have the stale-copy test?**
One lucky ordering proves nothing, and which losing answer comes back depends on timing, so the test insists only on what
must always hold: exactly one `204`. The stale-copy test arranges the order itself, so it fails every time the row version
is missing, instead of only sometimes.

**6. Tickets needs to know whether a person is staff. Why does it call `FindStaffAsync` instead of reading the users table?**
Who is staff is Identity's knowledge, and a module may not read another module's tables. The contract is the one service
window, and Identity can change how it answers without Tickets noticing.

**7. A request assigns a ticket to person `-5`, another to person `9999` who is a requester, another to ticket `0`. What status does each get, and what produces it?**
`-5` is `400`, from the validator, before the handler. A requester's id is `422` with `TICKETS-0011`, from the handler after asking Identity.
Ticket `0` doesn't exist, so the handler returns `false` and the endpoint answers `404`.

**8. Why is the role check on the endpoint, but "is the ticket taken?" in the domain?**
"Only role X may call this" doesn't depend on any data, so the endpoint's door answers it before the handler runs.
"Is it taken?" depends on the ticket's own state, so it is a rule of the ticket, in one place.

## Lesson 10 — The ticket's life

**1. Why is there one `ChangeTicketStatusHandler` for five endpoints, and what is the cost of that choice?**
The five handlers would be the same except for one line, so a bug fixed in one would be forgotten in the other four. The
cost is a `switch` with five branches: a new step means a new branch. It stays honest as long as every branch only
dispatches, and every rule stays in `Ticket`.

**2. A requester calls `/resolve` on their own ticket, and another requester cancels it. What does each get, and which door answered?**
The first gets `403`, from the endpoint's role door, before the handler runs. The second gets `404`, from the handler's
load: `GetVisibleTicketAsync` returns `null` for a ticket that isn't theirs, so the endpoint can't tell it from a missing one.

**3. Why does `GetVisibleTicketAsync` return `null` for both "no such ticket" and "not yours"?**
A `403` would tell a stranger that the ticket exists. A `404` tells them nothing, not even that ticket #7 is real.

**4. Lesson 09's handlers loaded a ticket by id. What changed, and why did `userIsStaff: true` stay safe there?**
They now load through `GetVisibleTicketAsync`, the one shared way. `userIsStaff: true` is safe because the endpoint's role door
only lets staff reach those handlers, so the handler never sees a requester.

**5. A resolved ticket is eight days old, and its requester clicks Reopen. What happens, and which code does the person see?**
`Ticket.Reopen` finds the 7-day window passed and throws, so the API answers `422` with `TICKETS-0009`. The status line
shows the message and a link to the code's page, and the ticket stays resolved.

**6. Why does the cancel button ask first, and why inline instead of in a pop-up?**
Cancelling can't be undone, so the person should read what it does before it happens. Inline, the question sits on the page
with buttons that say what they do, and it doesn't steal focus or break the back button like a pop-up dialog.

**7. What does `Fail<T>` do for `Get`, `Post` and `Create`, and what did each of them do before?**
It shows the error and answers "nothing" in the caller's own type: `null` for `Get` and `Create`, `false` for `Post`. Before, `Fail`
answered nothing and every caller wrote its own `return default`, with the busy-counting lines repeated in each method.

**8. Nothing closes a resolved ticket after seven days. Why is that honest, and when will it change?**
The reopen window is enforced (a late reopen is refused), but the ticket stays `Resolved` until an agent closes it, and the
lesson says so. Closing by itself needs a scheduler and a setting an admin turns on, which arrive in a later milestone.

---

## Lesson 11 — Replies and notes

**1. Why do a reply and an internal note share one handler and one endpoint? Where is the difference decided?**
They are the same act with one difference: who may read the message. The request carries an `isInternal` flag, and
`Ticket.Reply` decides what it means: only staff may write a note, and a note isn't a response to the requester.

**2. A requester sends `{ "body": "Psst", "isInternal": true }`. What do they get back, and which layer said no?**
A `422` with `TICKETS-0008`. The domain said no: `Ticket.Reply` knows the author isn't staff. The validator can't know,
because the body is well-formed.

**3. Why did lesson 09's version check not cover replies by itself? Which one line makes it cover them?**
A reply only inserts a message row, so without another change there is no `UPDATE` of the ticket and no version check.
`UpdatedUtc = nowUtc;` at the end of `Ticket.Reply` changes the ticket's row, so the save checks `xmin`.

**4. What does the stale-copy test use an internal note for, instead of an agent's public reply?**
A public reply from an agent also takes the ticket and opens it, which changes the row for other reasons and would hide the
missing `UpdatedUtc`. A note changes nothing on the ticket except `UpdatedUtc`, so it tests exactly that line.

**5. Two agents reply to the same ticket at the same moment. What does the slower one see, and what is the honest cost of that?**
A `409`, "Someone else changed this first", and the page reloads showing the other reply. The cost is that the second agent must
send theirs again. It's the price of never answering a ticket whose state you didn't see.

**6. Why is the priority change a `PUT` and not a `POST`, and why is `userIsStaff: true` safe in its handler?**
It replaces one field of something that exists, where a `POST` starts an action. `userIsStaff: true` is safe because the
endpoint's role door lets only staff in.

**7. Why does `Reply()` in the page keep the text when the send fails, and reload the ticket either way?**
The person typed a paragraph, and a `409` or a lost connection mustn't eat it. The reload shows the ticket as it is now,
including whatever the other person just wrote.

**8. Why can't staff edit a message or a subject?**
They are what people said. If they could be rewritten, nobody could trust the history of a ticket.

---

## Lesson 12 — Containers and CI

**1. Name three problems the shared `yasda_test` database caused.**
Yesterday's rows were still there, so a test could pass only because of leftovers. Two runs at once changed the same tables
and failed for no reason in the code. And every machine needed the same PostgreSQL, installed and set up the same way, which a
fresh machine, such as a build server, doesn't have.

**2. What is the difference between an image and a container? And a volume?**
An image is the frozen program with everything it needs, one file. A container is a running copy of it, isolated from the
machine. A volume is storage that lives outside the container, so the data survives when the container is removed.

**3. Give two reasons the course uses Podman. Would anything change if your company uses Docker?**
It's free for any use under the Apache license, and it runs rootless with no background service. Nothing changes with Docker:
both use the same OCI images, and Testcontainers talks to whichever it finds.

**4. Why did no test change when the factory moved to Testcontainers?**
Every test reached the database through `factory.OpenDatabase()`, so the factory was the only place that knew where the
database was.

**5. What does Ryuk do, and when does it matter?**
It's Testcontainers' cleaner: a small container that removes the test containers when the test run ends. It matters when the
run crashes or is stopped halfway, because then nothing else would remove them.

**6. A test run reports 95 percent coverage. What has that told you, and what hasn't it?**
That 95 percent of the lines ran during the tests. It hasn't said whether any test checked what those lines did: a line can run
without anything asserting on it.

**7. What is a surviving mutant, and what should you do about one?**
A small change Stryker made to the code that no test noticed: every test still passed. It's a bug your tests would miss. Either
write the test that kills it, or decide the change doesn't matter.

**8. Why does the coverage step say `if: always()`, and why doesn't the mutation job run on every push?**
So the report is made even when a test failed, which is when it helps most. The mutation run runs the tests once per mutant,
which is slow, so it runs only when someone presses **Run workflow**.

---

## Lesson 13 — Events and the outbox

**1. Why is calling Sla from `CreateTicketHandler` unsafe even if Tickets were allowed to reference it?**
It is two separate writes with no transaction around both. A crash between them saves a ticket with no clock; swapping the order gives a clock for a ticket that doesn't exist. That is the dual write problem.

**2. What does the outbox write in the same transaction as the ticket, and what does that guarantee?**
The ticket's events, as rows in the module's `outbox_message` table. Either the ticket and its events are both saved, or neither is, so an event can't be lost or invented.

**3. What is the difference between a domain event and an integration event? Which one lives in a `.Contracts` project?**
A domain event is in the module's own words and `internal`; only its own module hears it. An integration event is plain data, `public`, and other modules hear it. The integration event lives in `.Contracts`.

**4. The outbox delivers at least once. What must every handler therefore be, and how does `StartClockOnTicketCreated` achieve it?**
Idempotent: hearing an event twice must leave the same result as once. It checks whether the clock exists first, and treats a unique-key violation (a racing delivery got there first) as success.

**5. Why did a new ticket's event say "ticket #0" before we added the sequence?**
The interceptor writes the event before PostgreSQL hands out the identity value, so the new ticket still had number 0.

**6. Why does the migration drop the identity before it creates `ticket_id_seq`, and why does it call `setval`?**
An identity column owns a sequence named `ticket_id_seq`, the very name we want; dropping the identity removes it. `setval` starts our sequence above the highest existing ticket so the next ticket doesn't reuse a number.

**7. Why does `SlaClock` compute due times from the event's time and not from "now"?**
A delivery can arrive hours late. A deadline worked out from "now" would move; from the event's own time it never does.

**8. Why does `StartClockOnTicketCreated` catch a unique-key violation instead of letting it fail?**
Two deliveries of one message can race; both see "no clock yet", one wins. The loser's failure means the clock exists, which is the answer wanted, so it must count as success.

**9. What does `FOR UPDATE SKIP LOCKED` let two copies of the app do?**
Each takes different messages: rows one dispatcher has locked are skipped by the other, so nothing is delivered twice at the same moment.

**10. What happens to a message whose handler fails ten times, and why is that better than deleting it?**
It is parked: left in the table with its error. A parked message is a fact a person needs to look at; deleting it would hide that something that should have happened did not.

**11. A ticket is resolved with no reply and shows "Breached". Is that a bug? Why?**
No, it is a decision. Only an agent's public reply stops the response target, so a ticket fixed without ever answering keeps showing its unanswered target. The cost is that a quickly fixed ticket can still look breached.

---

## Lesson 14 — Sla answers, the screens show it

**1. Why does Tickets keep a copy of the deadlines instead of asking Sla for each row?**
A page of twenty rows would be twenty calls into another module, and the queue could not sort by deadline in one SQL query, since no SQL may cross a schema.

**2. What does "eventual consistency" mean for the queue, and why is it fine here?**
The copy catches up a moment after Sla's answer, so for a second or two the queue can show the old deadline. Deadlines are measured in hours, so nobody can tell.

**3. Why is `ticket_sla` its own table, and not columns on `ticket`?**
Saving deadlines must not change the ticket's row, or its `xmin` row version would change and an agent's save would fail for no visible reason. A separate table also raises no ticket event.

**4. What does `TicketSla.Apply` do with a version it has already seen, and with an older one?**
Nothing: `if (version <= Version) return false;`. Only a newer version is taken, and the caller learns whether it was.

**5. Why does the v2 migration drop the old functions before creating the new ones?**
A function can't change what it returns, so `CREATE OR REPLACE` would fail. The old ones are dropped, and the v2 files create them again.

**6. Where is a requester's deadline removed, and which test proves it?**
In the handlers: `SearchTicketsHandler` empties the two columns and `GetTicketHandler` leaves the whole `Sla` null for anyone who isn't staff. `A_requester_never_receives_SLA_fields` proves it at the API.

**7. Why does the browser compare two times with "now" instead of asking the server how long is left?**
The server decides what "at risk" means and sends two times. The browser compares them with its own clock, so "1h 10m left" stays true as minutes pass without any request.

**8. Why does the architecture test for integration events wait until this lesson?**
It fails for an integration event no other module handles. Until Tickets listened to `DeadlinesChanged` it would have failed; now it can pass.

---

## Lesson 15 — Observability

**1. What are the three things a trace, a metric and a log each tell you?**
A log says what happened to one thing, a metric says how much of something there is over time, and a trace shows the path of one request as a tree of timed spans.

**2. Why must the liveness check never look at the database?**
A database outage would then make the platform restart a healthy app, again and again, fixing nothing. Liveness only says the process is running.

**3. Why is a message that was given up on "degraded" and not "unhealthy"?**
The app still serves requests; only something that should have happened didn't. Unhealthy would trigger a restart that fixes nothing. Degraded says a person is needed.

**4. What does `traceparent` hold, and where is it written and read?**
The trace id and span id of the running request, in a 55-character W3C string. `OutboxMessage.From` writes it into the row; the dispatcher reads it and uses it as the parent of the delivery span.

**5. Why is `trace_parent` a nullable column?**
Rows already in the table have none, and a message written when nothing was being traced has none either.

**6. What is the difference between a counter and a gauge? Which does the backlog use?**
A counter only goes up, so a tool shows its rate. A gauge goes up and down and is read when metrics are collected. The backlog (pending, parked) uses gauges.

**7. Why is `/health` left out of the traces?**
A probe every few seconds would bury the real requests.

**8. Why is the dashboard its own project, and what does the app know about where telemetry goes?**
It is development only and must never be deployed. The app knows one setting, `OTEL_EXPORTER_OTLP_ENDPOINT`, and nothing about any vendor.

---

## Lesson 16 — Users and the sign-in log

**1. Why do we never write to Identity's tables with our own SQL?**
We would skip what Identity does for us: hashing the password, checking its strength, keeping the lockout count and the security stamp. We use `UserManager` to write, and our SQL functions only to read.

**2. Which rules live in `StaffAccountRules`, and why in the domain?**
Nobody disables their own account, the last active admin stays, nobody changes their own role, and a role must exist. They are business rules ("is this allowed?"), so they are plain functions that throw a `DomainException` with a code, testable without a database.

**3. What does a new security stamp do, and when do we change it?**
It makes every cookie and token the person holds stop working at its next check. We change it when a role changes, when an account is disabled, and when someone signs out everywhere.

**4. Why is a failed sign-in for an unknown email recorded as `InvalidCredentials`?**
So neither the log nor the API's answer reveals which emails exist: a wrong guess at a real account and at a made-up one look the same.

**5. Why does the first admin come from configuration, and why does it do nothing once users exist?**
A fresh install has no users and self sign-up is blocked, so nobody could create the first account. Once users exist it is ignored, so a setting someone forgot to remove can't recreate an account later.

**6. What are the two documented hooks we use on `SignInManager`?**
`CanSignInAsync`, where a disabled account is refused, and `PasswordSignInAsync`, where every attempt is recorded. Hashing, lockout and tokens stay Identity's.

**7. Why does the change-password handler sign the person in again?**
Changing the password changes the security stamp, which would end the current session too. Signing in again re-issues the cookie.

**8. Why is `SmtpEmailSender` allowed to log the message instead of sending it?**
With no SMTP host configured (development), logging lets the forgot-password flow be followed without a mail server. In production the host is set and it sends.

---

## Lesson 17 — Teams

**1. Why do teams live in Identity, and what will Tickets keep of one?**
A team is a set of people, and people belong to Identity. Tickets keeps only the team's number and a copy of its name, with no foreign key across schemas.

**2. What are the three notify modes, and who is told in each?**
Team leads only (the leads); team leads and selected members (the leads plus the ticked members); everyone (every member). Only active accounts are told.

**3. Who hears about a ticket that has no team?**
Every active team lead.

**4. Why can't a team's members change without going through the team?**
Adding one has a rule (only staff), and the team's own row must change when its members do, or its row version would never be checked and a stale save would slip through.

**5. Why is "is this name taken?" answered outside the `Team` and passed in?**
It needs the database, and the domain must stay free of data access. The caller finds out and passes `nameTaken`; the team decides what to do about it.

**6. Why does `team_member.user_id` have no foreign key, and what is the cost?**
The ids have different types, and the island rule keeps later modules from joining across schemas. The cost: the database wouldn't stop a member row pointing at a deleted user. Accounts are only ever disabled, and disabled members are never told.

**7. Why is the notify list one query behind `ITeamDirectory` and not copied where it is needed?**
Two copies drift apart. Identity owns the data, so Identity answers, and everyone asks the same question the same way.

**8. Why does changing `list_staff`'s arguments need a `.v2` file and a migration that drops the old function?**
A released script is never edited, and a function with different arguments is a different function: the old one would stay beside the new one unless the migration drops it.

---

## Lesson 18 — Categories and routing

**1. Why does a ticket carry a copy of its team's name, and not ask Identity each time?**
One call per row of the queue would be slow, and the queue could not filter by team in one SQL query. Tickets keeps the team's number and a copy of its name, and an event keeps the copy up to date.

**2. Why is "is this person in the team?" asked in the handler and passed to the ticket?**
The domain must stay free of calls to other modules. The handler asks Identity and passes `isMember`; the ticket decides what the rule says, so it can be unit tested with no database.

**3. Why does `Reply` need the same membership guard as `Take`?**
An agent's public reply to an unowned ticket takes it. Without the guard, an agent outside the team could take a team's ticket by replying, a back door round `Take`.

**4. What happens to a ticket's owner when a team lead routes it to a team they are not in? To its status?**
The ticket loses its owner. An Open or Pending ticket goes back to New, because a ticket in progress always has an owner.

**5. Why do `Take` and `Assign` default their `isMember` flag to `false`?**
The safe side: forgetting to pass it can only refuse someone, never let the wrong person in.

**6. Why does `RenameTeamCopies` ask Identity for the current name?**
Two quick renames can be delivered in either order, so the name in the event may already be old. The current name is the truth.

**7. What makes `RenameTeamCopies` safe to run twice?**
It only updates rows whose copy differs from the current name, so a repeat finds nothing to change.

**8. Why does `BigintArrayParameter` exist?**
Dapper turns a list parameter into `(@a1, @a2)`, which suits an `IN` clause but breaks a function argument. The class passes the list as one real PostgreSQL `bigint[]`.

---

## Lesson 19 — Email

**1. Why must a handler in the post office only queue mail, and not send it?**
The dispatcher retries all of a message's handlers if one fails. A mail server that is down would make the whole delivery fail, so unrelated handlers, such as Sla's clock, would never run, and the message would end up parked.

**2. What makes queueing the same mail twice harmless?**
Each mail has a unique key, `"kind:eventId:userId"`. Queueing an existing key does nothing, and a race between two deliveries is settled by the unique key: the loser counts as success.

**3. Why does Tickets never see an email address?**
It calls `IMailQueue.QueueAsync` with a user number. Identity looks up the address and skips a disabled or unknown account, so the address stays in the module that owns it.

**4. What is `EventId` for?**
It names one happening. It becomes part of each mail's key, so a redelivered event queues each mail once.

**5. Who gets mail when a requester replies to a ticket nobody has?**
The team's notify list (the leads, plus whoever the notify mode adds), or every active team lead when the ticket has no team.

**6. Why does an assignment to yourself send nothing?**
It isn't news to you. `Take` passes the agent as both the assignee and the assigner, and the handler skips that case.

**7. What is the one gap the mail queue can't close, and why?**
A crash between the mail server accepting a mail and the row being marked sent sends it twice after the restart. There is no transaction across the mail server and our database.

**8. Why is `IMailer` a singleton?**
The transient `IEmailSender` depends on it, and a transient service can't depend on a scoped one. The mailer holds no state, so a singleton is fine.


## Lesson 20 — The knowledge base, part one: articles and the review

**1. Why does an article keep a working copy and numbered versions, and not one body and a status?**
Editing and reading need different things. Editors need a place to change words freely; readers need text that never changes under them. A published article's working copy can be rewritten while readers keep reading the last version, and every version records who published it and when.

**2. Who can't publish an article, and what is the exception?**
The person who last changed the text. An Admin is the exception, so an installation with a single person in it can still publish. The trail records who did it either way.

**3. Why does every method of `Article` set `UpdatedUtc`, even one that only adds a history row?**
The article's row carries PostgreSQL's `xmin` as its version. A change that only adds a row to a list leaves the article's own row untouched, so its version doesn't move, and two people changing it at once would both succeed. Touching the article makes the second one fail.

**4. Why are `MayEdit` and `MayManageEditors` static?**
So a query, which can't load the article, can ask the same question the article asks, on the data it just read, to decide which controls to show. One rule, written once.

**5. Who may edit an article, and which of them is decided by another module?**
The author, someone on its edit list, a KbEditor or Admin, and a team lead of the author's team. The last is a fact about teams, so Identity answers it (`LeadsTeamOfAsync`) and the handler passes the answer in.

**6. Why does `Publish` compare the publisher with `LastEditedById` and not with the author?**
The rule is about the words, not the job. If a KbEditor rewrites someone's draft, the KbEditor wrote what is now in review, so someone else has to approve it. Comparing with the author would let the rewriter approve their own rewrite.

**7. Why does a module that raises no events still have an `outbox_message` table?**
The outbox dispatcher, its backlog gauges and its health check look for that table in every module's schema. Without it, they would log an error on every tick.

**8. Why does the article write its own history, and not an event handler?**
An event would need a handler to justify it, and a handler runs after the commit, so a crash could lose the line. The article adds the history row in the same save as the change, so the trail can't be forgotten and can't disagree with what happened.

## Lesson 21 — The knowledge base, part two: readers and screens

**1. What does a reader see while a published article is being edited, and why?**
The last published version. Readers read versions, never the working copy, so editing changes nothing for them until a KbEditor publishes.

**2. Why does a requester get a 404, and not a 403, for an Internal article?**
A 403 says "this exists, but not for you". A 404 says nothing, so a requester can't tell an Internal article from a draft, an archived article or one that never existed.

**3. Why does the reader's visibility rule live in SQL, and why does it read the version's columns?**
A query handler can't load the article, and a list couldn't ask it about every row. The rule is a plain `WHERE`. It reads the version's columns, so an editor switching the working copy to Internal, or rewriting it, changes nothing for readers until publishing.

**4. Why does the handler decide "may read Internal" by "is staff", and not by "is not a requester"?**
A role added later would otherwise read Internal articles by accident. Deciding by "is staff" makes the narrow view the default.

**5. What is stored when an article is read, and what is deliberately not?**
One number per article per day. No person is stored, so there is nothing personal to keep or delete.

**6. Why is counting a view a `POST`, and why one atomic statement?**
A `GET` that changes something is counted by link prefetches and crawlers. One insert-or-add statement means two readers at the same moment both count, which a read followed by a write would lose.

**7. Why must the view statement check visibility too?**
Otherwise a requester could raise the count of an article they may not see, and so push it up the popular list.

**8. Why does the popular list use the same rule as the reader list?**
A list of the most read articles must not show a requester a title they couldn't open. The same filter, on the same version columns, keeps the two lists consistent.

---

## Lesson 22 — Business hours: time that only counts while you are open

**1. Why does `Add` count one local date at a time instead of adding hours to the start?**
Because a day is not always 24 hours long and not always open. Each local date has its own open stretch (none on a holiday or a closed weekday), and on the night the clocks change the stretch is an hour shorter or longer. Counting date by date, in the calendar's zone, handles all of that with one rule.

**2. Why is a deadline that lands exactly at closing time left at closing time?**
Because a reply made at that minute is on time. If the deadline moved to the next morning, a team that answers at 17:00 sharp would be given extra hours it never asked for, and one that is a minute late would look on time.

**3. What does `Between(a, Add(a, d))` equal, and which test says so?**
`d`. `Between_a_start_and_its_deadline_is_exactly_the_duration` checks it for thousands of generated starts and lengths.

**4. Why do the property tests run in two time zones?**
Manila never changes its clocks, so it shows the rules without surprises. New York skips an hour in spring and repeats one in autumn, which is where hand-written time math breaks. The same properties must hold in both.

**5. Why does `WorkCalendar.Change` check everything before it changes anything?**
So a refused change leaves the calendar exactly as it was. A half-applied week (some days changed, then an error) would be saved by nobody, but it could still be read from memory by the code that called it.

**6. Why does every change to a holiday touch the calendar's own row?**
The row's version is what refuses a second admin working from an older copy. A new holiday row alone would not change it, so the domain method also updates `UpdatedUtc`.

**7. Why is the time zone a row an Admin edits, and not a setting in `appsettings.json`?**
An organization changes its time zone on a screen, not by editing a file on the server. The calendar is business data, and every business value in YASDA is a row.

**8. What is `CompanyZone` for, and what does it assume about how YASDA runs?**
It holds the organization's time zone in memory, so `TimeProvider` can say what "today" means without a database call. It assumes one running instance, the course's target. Two instances would each need to hear about a change.

## Lesson 23 — Holidays and the business hours screen

**1. Why does a list of holidays go through one domain method, `AddHolidays`, instead of adding them one at a time from the handler?**
So the calendar can check every name before it changes anything, and so a list and a file follow the same rules. Added one at a time, a bad holiday in the middle would leave half the list saved.

**2. What happens when one line of an imported file is wrong, and why?**
Nothing is imported, and the message names the line (`Line 3: ...`). Importing the good lines would leave holidays missing, and nobody would know which.

**3. Which two kinds of holiday are not in the Philippine list, and why?**
Eid'l Fitr and Eid'l Adha, because the proclamations say their dates are set later, by separate proclamations; and holidays that apply to one region only, such as the Metro Manila days of November 2026. An Admin adds them on the screen.

**4. Why does loading a list twice change nothing the second time?**
A date that is already a holiday keeps its name and is skipped, so the second load finds nothing new. It also means a list never renames a holiday an Admin wrote.

**5. Why is the file sent as a string in JSON and not as an upload?**
So it goes through the one validation filter every `/api` request passes, which can refuse an empty file or one that is too large before the handler runs.

**6. Why does the Remove button's accessible name include the holiday's name?**
A table of holidays has many Remove buttons. A screen reader user hears each one's name, so "Remove Christmas Day" says which one it is. Browser tests find the button the same way.

**7. Why does every action on the page reload the calendar, even when it was refused?**
A refused change must not look saved. Reloading shows the calendar as it really is.

## Lesson 24 — Deadlines in open hours, and the pause

**1. Why is the at-risk point a stored column, three quarters of the way through the open time, and not "the due time minus a quarter of the target"?**
Subtracting from the due time only works when time is continuous. In open time, the last quarter of a target can be on the other side of a weekend, so the point has to be asked of the calendar. It is stored with the due time so the scheduler and the screens read the same answer.

**2. Why does `Recalculate` leave a finished target alone?**
A met target must not move later and a missed one must not move earlier. What happened has happened; only targets still running are worked out again.

**3. Why are the new calendar and the new due times saved in the same `SaveChangesAsync`?**
So the rules and the deadlines they produce are saved together or not at all. Saved separately, a crash between the two would leave deadlines counted under rules that no longer exist.

**4. What does a policy change now do to a ticket that is already running, and what did it do in lesson 14?**
Now it works the running ticket's deadlines out again with the new numbers. In lesson 14 a policy change applied only to tickets filed after it.

**5. Why does `Pause` need no calendar, while `Resume` does?**
A pause only has to remember when it started. The open time it lasted can only be known when it ends, and counting open time is the calendar's job.

**6. A ticket is paused over a weekend. How much does the pause add to the deadline, and why?**
Only the open time inside it, so from Friday 16:00 to Monday 09:00 it adds two hours (one on Friday, one on Monday). The closed days were never counted, so they cannot be given back.

**7. Why must a resolution during a pause end the pause first?**
So the paused time is added to the deadline before the resolution is measured. Otherwise a ticket resolved after a long wait would look late, even though the time it waited never counted.

**8. Why are `NextDueUtc` and `AtRiskFromUtc` `null` while paused?**
Nothing is due while no time counts, so nothing can be breached or at risk. A deadline shown for a paused clock would be a promise the team is not under.

**9. Why does the migration for the at-risk columns say what the old rows get?**
A new `NOT NULL` column in a table with rows needs a value for the rows already there. EF Core would give them the year 1, and every old clock would claim to be at risk since then.

## Lesson 25 — Breaches: the scheduler that warns and escalates

**1. Why are deadlines rows and not timers, and what does the scanner read?**
A timer lives only in memory, so a restart loses it, it cannot follow a calendar change, and two copies of the app would both fire it. A row survives all of that. The scanner reads each clock's `next_check_utc`, the next moment anything needs doing for it.

**2. What do `FOR UPDATE` and `SKIP LOCKED` each do, and what goes wrong without them?**
`FOR UPDATE` locks the rows the query returns until the transaction ends. `SKIP LOCKED` makes a second scanner skip locked rows instead of waiting for them. Without the lock, two scanners could take the same clock and raise the same breach twice (the row version would stop one of them, but only by failing).

**3. Why is a target that is already late breached and not warned?**
A warning says "this is about to be late". If the deadline has passed, the warning is false and the breach is the news. After an outage, nobody should get a flood of stale warnings.

**4. Why is a breach `now > due` and not `>=`?**
A reply made at exactly the due time is on time. A breach at that instant would announce a failure that has not happened.

**5. Why are the clock's change and its event saved in the same `SaveChanges`?**
So they succeed or fail together. If the clock were marked first and the event lost in a crash, nobody would ever hear of the breach; if the event were saved first, a restart could send it twice.

**6. Why does Tickets, and not Sla, send the mail about a deadline?**
Sla knows deadlines, not people or ticket details. Tickets knows who has the ticket and which team it belongs to, and it already has the mail queue and the link to the ticket.

**7. Why does the mail handler return when the ticket is gone, instead of throwing?**
A handler that throws makes the outbox deliver the event again, and again. A deadline for a ticket that no longer exists is not worth blocking the outbox for.

**8. What does the migration do for clocks that are already running, and why?**
It gives each one its first check time: when its next target enters its last quarter. A running clock with no check time would never be looked at until something else changed it.

**9. Why does `Task.Delay` take the `TimeProvider`?**
So a test can move time instead of waiting for it. The delay and everything else in the scheduler use the same clock.

**10. Who is told when an article is submitted for review, and who is not?**
The KbEditors, or the Admins when there are no KbEditors. Not the person who submitted it: nobody is mailed about their own step.

## Lesson 26 — Automatic rules: closing, reminding and cancelling

**1. Why is a rule with no number off, and why is that safer than a default?**
A default would act on the first day, on tickets nobody expected it to touch. With no number the rule does nothing until an Admin chooses the days, so every automatic change was a person's decision.

**2. Why does the third rule cancel the ticket instead of closing it?**
Nobody resolved a ticket the requester never answered. Closing it would count it as a resolution and flatter every report. Cancelled says what happened, and the reason on the ticket and the mail to the requester say it was automatic and not solved.

**3. Where does the range of a number get checked, and where does the "cancel after the reminder" rule, and why?**
The range (1 to 365) is a shape, checked by the request's validator before the handler runs. The ordering rule needs the other numbers, so it is a business rule and belongs to `AutomationSettings`, answered with `TICKETS-0018`.

**4. Why are tickets past the cancel limit handled before the reminder?**
Otherwise a ticket that has already waited long enough to be cancelled would be reminded first, in the same pass.

**5. Why is each ticket saved by itself?**
So a ticket that someone else is editing (a concurrency error) is skipped and found again at the next pass, and one failure never stops the rest.

**6. What does the migration do for tickets that are waiting today, and why?**
It sets "waiting since" to the ticket's last change. The rules count from that column, so without it no waiting ticket that exists today would ever be reminded or cancelled.

**7. What does the requester receive when a ticket is cancelled automatically?**
A mail saying the ticket was cancelled because they did not answer, that it was not solved, and how to open a new one.

**8. Why does the runner take at most 100 tickets per rule per pass?**
So no pass runs for minutes. The next pass takes the rest.

## Lesson 27 — A different SLA for a category

**1. Why is an override per category and priority, and not one pair of numbers per category?**
A category needs a different answer for each priority: an outage may be Critical in one hour and a Low request in a day.

**2. Why does Sla keep only the category's number, with no foreign key and no name?**
The category belongs to Tickets. No foreign key crosses a module's schema, and the screen gets names from Tickets' own endpoint.

**3. How does Sla know whether a category exists?**
It asks Tickets through `ICategoryDirectory` in Tickets' Contracts project. An unknown category is a 404.

**4. What does a ticket that changes category do to its clock?**
Tickets raises `TicketCategoryChanged`; Sla asks which numbers apply to the new category and priority, and the clock works its running targets out again from the start. A finished target keeps its due time.

**5. Why does the recalculator have to know about category policies?**
Otherwise a changed calendar would recalculate every clock with the installation's numbers and undo every override.

**6. Why does `Ticket.Route` raise the category event only when the category differs?**
Routing a ticket to the category it already has changes nothing for Sla. An event for it would make it recalculate for no reason.

**7. Why was the policy's rule moved into `PolicyTargets`?**
Two classes now need the same rule. One shared copy cannot drift apart.

**8. What does a clock that existed before this lesson use, and why?**
The installation's numbers. Nobody told Sla its ticket's category, and Sla may not look into Tickets' tables. It learns the category when the ticket changes category.


## Lesson 28 — Attachments: files on tickets, stored and served safely

**1. Why do we decide the kind of file from its bytes, and not from its name or the content type?**
Both the name and the content type are only what the sender says. A program called `holiday.png` arrives with `image/png`. The first bytes are what the file really is.

**2. Why must a file's name still fit its kind, after the bytes have said "this is text"?**
A shell script is valid text, so the bytes alone cannot tell it from a notes file. Only `.txt`, `.log` and `.csv` are accepted as text, so `run.sh` is refused.

**3. Why is the stored name a `Guid`, and not the person's file name?**
A person's name can contain `../` and overwrite a file elsewhere. A generated name has nothing a person typed, so there is nothing to traverse. The person's name is only text in the database.

**4. Why is the upload a raw `application/octet-stream` body and not a form?**
A form makes ASP.NET Core demand an antiforgery token. A page on another site can post a form, but cannot send `application/octet-stream` without a CORS preflight, which the API refuses. So the raw body is as safe as the JSON endpoints, with no antiforgery machinery.

**5. In the upload handler, why does the file go to disk before the row, and in the remove handler the row before the file?**
There is no transaction across a disk and a database, so a crash between the two writes leaves something behind. A file nobody points to is harmless. A row pointing at no file is a download that can never work. So the harmless leftover is always the file.

**6. What happens to an upload when a virus scanner is set up but does not answer, and why?**
It is refused (`TICKETS-0026`). Letting files through because the scanner is down would turn the scanner off exactly when someone wants it off.

**7. Why does `ReadAsync` stop as soon as the body passes the limit?**
So a person who sends a huge body costs the server only the limit's worth of reading, not the whole body.

**8. Why does `Ticket.RemoveAttachment` return `null`, not an error, for an internal file a requester asks about?**
An error would say "it exists, but you may not". The answer for a file someone must not know about is "no such file", the same as lesson 09 does for other people's tickets.

**9. Where does the rule "a requester never sees internal files" live, and why there?**
In the SQL functions' `WHERE` clauses. A file the person may not see is then no row at all, so no handler can forget to check.

**10. Why does the screen check the file's size when the server checks it too?**
The screen's check saves a long upload the server would refuse. It is a courtesy. A person or a script can skip the screen, so the rule that protects is the server's.

**11. What does `Content-Disposition: attachment` protect against, and which header will lesson 32 add alongside it?**
It makes the browser save the file instead of showing it, so a file that slipped through cannot run as part of our site. Lesson 32 adds `X-Content-Type-Options: nosniff`, so a browser never guesses a different content type.


## Lesson 29 — Search: finding tickets and articles, and answers before a ticket exists

**1. Why does `ILIKE '%word%'` get slower as the table grows, and what makes the GIN index fast?**
A leading `%` means no index can be used, so the database reads every row. A GIN index lists, for each word, the rows that contain it, so a prefix search looks up words instead of reading rows.

**2. Why do we use the `simple` configuration and not `english`?**
`english` stems words and drops stop words, which mangles Filipino and mixed Taglish. `simple` matches words as typed, and a prefix covers most of what stemming would.

**3. Why can the index not be built on `unaccent(...)` directly, and what do we do about it?**
`unaccent` is not declared `IMMUTABLE`, and an index needs an expression that always gives the same answer. We wrap it, naming its dictionary, in our own function declared `IMMUTABLE`, which promises the dictionary never changes.

**4. Why do we rebuild a `tsquery` from words instead of pasting what the person typed?**
A `tsquery` has its own syntax (`&`, `|`, `!`, `:*`, brackets). Pasted, a person's characters would become query syntax, and a stray one would be an error. Rebuilt from letters and digits, nothing a person types can be syntax.

**5. What does `ForTsQuery("pri jam")` return, and how is `ForAnyWord("pri jam")` different?**
`pri:* & jam:*`, every word a prefix and all required. `ForAnyWord` returns `pri:* | jam:*`, where one word is enough.

**6. What stops a requester from finding a ticket by a word in an agent's internal note?**
The message subquery in the SQL only looks at a message when `p_include_internal` is true or the message is not internal. The handler passes `IsStaff` as that flag, so a requester's search never looks at an internal note.

**7. Why does a search for only `%` find nothing, now that `p_search` is not null?**
`ForTsQuery("%")` is `null`, so the full-text conditions never match. `p_search` is `\%`, which matches no number and no name. Every way to match fails, so nothing is found.

**8. Why does `search_tickets` need a migration that drops the old function, and not just `CREATE OR REPLACE`?**
The arguments changed, so PostgreSQL treats the new definition as a different function and the old one would stay. The articles' functions only renamed a parameter, which `CREATE OR REPLACE` also refuses.

**9. Why do suggestions use "any word may match" while search uses "every word must match"?**
A person narrows a search by adding words, so each word should narrow it. A suggestion is made from a whole sentence ("printer is not printing since morning"), and requiring every word would match nothing.

**10. Why does the new-ticket page keep a second field, `_suggestFor`, instead of passing `_subject` to the component?**
`_subject` changes with every key, and the component would ask the API each time. `_suggestFor` is only set when the field loses focus, so the API is asked once the person has finished the subject.

**11. Why did `Nothing_of_ours_lands_in_the_public_schema` need to change, and what is it still protecting?**
Creating the `unaccent` extension in `public` puts the extension's own functions there. The test now skips anything an extension owns. It still catches a function of ours created without its schema name, which would land in `public`.


## Lesson 30 — Knowledge base extras: tags, "Was this helpful?" and articles that fall due

**1. Why are tags a `text[]` on the article and not a table of their own, and what does that cost?**
A tag has no description, owner or settings, only a word, so two more tables would add work for nothing. A list of tags is one `unnest` away and a filter is `= ANY(tags)`. The cost: fixing a typo in a tag means editing every article that carries it.

**2. Why does a published version keep its own copy of the tags?**
Readers see the published version, not the working copy. A tag an editor adds to a draft must not reach readers until that draft is published, the same rule as the title and the body.

**3. Why does `ArticleTags.Clean` run inside `Article.Create` and `Article.Edit`, and not in the handler?**
The rule "tags are clean" belongs to the article. Any code that creates or edits an article, now or later, then gets clean tags without having to remember to ask.

**4. Why does Dapper need a type handler for `string[]`?**
EF Core maps a `string[]` to a PostgreSQL `text[]` by itself, but Dapper does not know how to fill a record's `string[]` from a `text[]` column. The handler tells it.

**5. How does `INSERT ... ON CONFLICT DO UPDATE` stop a person having two votes, even when two requests arrive at once?**
The table's key is the article and the person, so a second insert for the same pair is a conflict, and the statement says what to do: replace the answer. PostgreSQL deals with simultaneous statements one after the other, so the second finds the first and updates it.

**6. What does it mean when the vote handler returns `false`, and why does the API answer 404?**
The `SELECT` inside the insert found no article this reader may see (not published, archived, or Internal for a requester), so nothing was inserted. A 404 does not reveal whether the article exists.

**7. Why do we store `ReviewedUtc` and not an `IsStale` flag?**
A flag has to be kept up to date by a job, and is wrong whenever the job does not run or the rule changes. A review date never goes wrong, and "due" is worked out from it at the moment of reading.

**8. Why does `review_due` return `false` and not `NULL` when reviews are off or an article was never reviewed?**
Both cases make the sum `NULL`, and a `NULL` in a boolean column is confusing and not "true". `coalesce(..., false)` turns it into a plain "not due".

**9. Why does `review_due` take `p_now` as an argument instead of calling `now()`?**
So the application's clock, the one a test can move, is the one that counts, as in the other lessons.

**10. What does `MyVote` being `null` mean, and how is it different from `false`?**
`null` means the person has not answered. `false` means they answered "no, it didn't help". The screen shows nothing for `null`.

**11. Why does the migration give already-published articles a review date?**
An article with no review date is never due, so the articles that existed before could never fall due. Their current version's publish date is the closest true answer.

**12. Why does the tag list only count articles the reader may see?**
A tag that leads to no article is useless, and a tag that exists only on an Internal article would reveal to a requester that such an article exists.


## Lesson 31 — Reports: are we keeping our promises?

**1. Why can Tickets not work out how long a ticket took, and what do we do about it?**
The promise was open time with the waiting-on-the-requester time taken out, and only Sla has the business calendar and the pauses. Tickets may not look into Sla's tables. So Sla works the minutes out when a target stops and sends them in `DeadlinesChanged`, and Tickets keeps its own copy.

**2. Why are the two new members of `DeadlinesChanged` optional?**
Messages already in the outbox were written without them. A member with a default makes those old messages still readable. Adding optional members is safe while messages are in flight; removing or renaming one is not.

**3. Why do tickets that finished before this lesson have no time in the "how long" report?**
Nobody told Tickets how long they took, and Tickets cannot work it out. They are still counted as answered or resolved, but their time is empty. A one-off event per ticket would fix it; the lesson leaves that out.

**4. Why does `ReportRange` end at midnight after the last day, instead of the end of the last day?**
"Up to midnight after" is an exact moment and the end is exclusive. A ticket filed at 23:59 is in, one filed at midnight is out, and no instant is counted twice or dropped.

**5. What does `ReportRange` do with a day whose midnight does not exist, and why?**
In a few zones the clock jumps at midnight (23:59 to 01:00). `IsInvalidTime` detects it and the day starts at the first moment that exists, an hour later. Without it the conversion would throw on that one day of the year.

**6. What is CSV injection, and what makes a cell safe?**
A text cell starting with `=`, `+`, `-` or `@` can be run as a formula when the file is opened in a spreadsheet, and the text came from a requester. An apostrophe in front makes it plain text.

**7. Why does `Csv` write numbers and dates with the invariant culture?**
On a computer set to a locale where the decimal separator is a comma, `12,5` would break a comma-separated file. Invariant culture writes the same text on every computer.

**8. In `report_sla_compliance`, what is the difference between `COUNT(*)`, `COUNT(s.response_met)` and `COUNT(*) FILTER (WHERE s.response_met)`?**
`COUNT(*)` counts every ticket. `COUNT(s.response_met)` counts only those whose response target has finished (the column is not null): "measured". The `FILTER` counts those where it is true: "met".

**9. Why do we show the median and the 90th percentile, and not an average?**
An average hides the slow tickets, and a few very slow ones skew it. The median says what half the tickets did, and the 90th percentile says how slow the slowest tenth are.

**10. How does a team lead see only their own teams, and what do they see if they belong to none?**
`ReportScope` gives the SQL the ids of the lead's teams, and the function filters with `team_id = ANY(...)`. A lead with no teams gets an empty list, which matches nothing, so the report is empty.

**11. Why does a paused ticket not appear on the breached list?**
Its clock is stopped while it waits on the requester, so it is not late, whatever the due time says.

**12. Why are the four report endpoints written out one by one, with their own column lists, and not made into one generic function?**
Each one's column headers and file name are spelled out where a reader looks for them. A generic version would need a column definition per row type, a longer and harder file than four short lambdas.


## Lesson 32 — Security and privacy: closing the doors we left open

**1. What does `X-Content-Type-Options: nosniff` stop, and which download did lesson 28 promise it for?**
It stops a browser guessing a different content type from the bytes (a text file turned into a script). Lesson 28 promised it for attachment downloads, together with `Content-Disposition: attachment`.

**2. What is a Content-Security-Policy, and why does the API get `default-src 'none'` while the pages get a longer one?**
A list of rules the browser enforces about what a page may load and run, the last defence against cross-site scripting. JSON needs no scripts, styles or images, so the API's policy allows nothing. The Blazor pages need their own scripts, WebAssembly and styles, so theirs allows those from our own address only.

**3. Why does the page policy allow `'wasm-unsafe-eval'` but not `'unsafe-inline'`?**
Browsers class running WebAssembly as `eval`, and the Blazor app is WebAssembly, so that one is needed and does not allow `eval` of text. `'unsafe-inline'` would allow inline scripts, which is how an injected script runs, so we never allow it.

**4. What does HSTS add that an HTTPS redirect does not, and why is it left out in development?**
HSTS makes the browser refuse plain HTTP for the site for a year, closing the gap of the very first plain-HTTP request before a redirect. A browser that sees HSTS for `localhost` would refuse plain HTTP on `localhost` for every project, so development leaves it out.

**5. Why do we not trust `X-Forwarded-Proto` in the code, and where do we switch it on instead?**
Anyone on the internet could send that header and pretend to be the proxy. We switch it on (`ASPNETCORE_FORWARDEDHEADERS_ENABLED`) only in the deployment that has the proxy in front, where only the proxy can reach the app.

**6. What is a CORS preflight, and what does our API answer it?**
Before a page on another site can send certain requests (such as JSON), the browser asks the server whether that origin is allowed. Our API's list of allowed origins is empty, so it gives no permission and the request never goes out.

**7. Why is the sign-in limit partitioned by address and the global limit by user?**
At sign-in nobody is signed in yet, and a guesser does not say which account they will try next, so the address is the only handle. For the rest of the API, a person's id gives one budget per person, wherever they are.

**8. Why must `UseRateLimiter` come after `UseAuthentication`?**
The global limiter's key is the signed-in person's id. Until authentication has run, the request has no known user.

**9. What can a thief do with a copy of the key table when the keys are not encrypted, and what can they do when they are?**
Unencrypted, they can sign a cookie for any user, the Admin included, without a password. Encrypted with a certificate whose private key is a file on the server, the table alone is ciphertext.

**10. Why does the application refuse to start without a certificate, instead of warning?**
A warning is easy to miss, and the hole would stay open for years. A refusal on the first run makes a forgotten setting impossible to ignore. Development turns the rule off explicitly.

**11. Why does the retention rule write down a ticket's file names before it removes the ticket, and delete the files after the save?**
Once the ticket is removed, its attachments are gone from the model, so we could no longer tell which files to delete. Deleting after a successful save means a failed save leaves everything as it was, and a failure deleting a file leaves only a harmless file nobody points to.

**12. Why does the matrix read the endpoints from `EndpointDataSource` and not from a list in the test?**
A hand-written list misses the endpoint someone adds next month. The app's own routing table is complete by definition, so every new endpoint is tested the moment it exists.

**13. Why does `The_matrix_covers_the_whole_api` exist, and what would happen without it?**
It checks that the matrix really read dozens of endpoints. Without it, if the routing table changed shape and the matrix read nothing, every other matrix test would pass without testing anything.

**14. Why is retention off by default, and why only counts, never contents, in the log?**
Deleting people's data is permanent, so it must be a decision an Admin makes. A log line with the contents of a deleted ticket would keep the very data we just deleted.

**15. Why do we shorten the lifetime of a bearer token, and where does an installation change it?**
A token is a password carried in the hand: whoever holds it is that person until it expires. Fifteen minutes for the access token and seven days for the refresh token limit how long a stolen one is any use. The numbers are `Auth:AccessTokenMinutes`, `Auth:RefreshTokenDays` and, for the browser's cookie, `Auth:CookieHours`.


## Lesson 33 — Deploying with Podman: all of YASDA on one server

**1. Why does the app connect as `yasda_app` and not as the owner, and what can `yasda_app` *not* do?**
If the app is ever compromised, the attacker has only the app's power. `yasda_app` can read and write rows, use sequences and run functions, but it cannot create, alter or drop anything, so it cannot destroy the schema.

**2. What does `ALTER DEFAULT PRIVILEGES FOR ROLE yasda_owner` do, and why does a migration next month not need a new `GRANT`?**
It makes everything `yasda_owner` creates from then on automatically usable (not changeable) by `yasda_app`. A table a later migration adds is covered by the same rule.

**3. Why are migrations a separate container that runs before the app, and not something the app does on start?**
A migration changes the structure, so it should be a deliberate step taken once with the owner's login, before the new code runs. The app's login cannot do it, and a bad migration should not take the site down on a routine restart.

**4. Why does the Dockerfile copy the project files and restore before it copies the source?**
Each step is a cached layer. Restoring packages takes minutes, and copying the project files first keeps that layer cached until a project file or a package changes, even when source files change.

**5. What are the two images the Dockerfile makes, and what is in each?**
`app` has the published YASDA and a folder for attachments, and runs as the unprivileged user. `migrate` has the four migration bundles and `migrate.sh`. Both start from the ASP.NET runtime image, so a server stores those layers once.

**6. What does `condition: service_completed_successfully` guarantee for `api`?**
The `migrate` container has finished with success before the app starts. If any migration fails, the app does not start on a half-migrated database.

**7. What does `${NAME:?message}` do that `${NAME:-default}` does not, and where do we use it?**
It stops Compose with the message when the variable is missing, instead of guessing a default. We use it for passwords, the certificate password and the public address.

**8. Why has the database no `ports:` line?**
Only the other containers need to reach it. Publishing a port would expose the database to the internet.

**9. Why is `ASPNETCORE_FORWARDEDHEADERS_ENABLED` set only in the Compose file, and not in the code?**
Trusting `X-Forwarded-Proto` is only safe when a proxy you control is the only way in. That is true in this deployment and not necessarily anywhere else the code might run.

**10. Why must the certificate file be readable by user 1654, and what are the two ways to arrange it?**
The app runs inside the container as user 1654, not as the person who made the file. Either make the file `644`, protected by its password, or give it to that user with `podman unshare chown 1654:1654` and keep it `600`.

**11. Why does the backup dump the database before it archives the attachments?**
Rows point to files. In this order, every file a dumped row points to is in the archive. The worst case is a file in the archive that no row points to, which is harmless.

**12. Why are backup files written as `.partial` first and renamed when they are complete?**
A crash during a dump then leaves a `.partial` file that the cleanup ignores, not a half-written file that looks like a good backup.

**13. Why should you restore a backup *before* you need to, and what does `restore.sh` lose?**
A restore is done on a bad day, and the first time must not be an emergency. It loses everything saved after the backup was made.

**14. What does a Compose profile do, and what happens to an upload while ClamAV is still downloading its signatures?**
A profile is a service that starts only when you ask for it (`--profile clamav`). While the scanner is not answering, uploads are refused with `TICKETS-0026`, because no answer means no.


## Lesson 34 — The production checklist: what "done" means

**1. Name the eight promises, and say which test keeps one of them true.**
SLA clocks survive a restart; requesters see only their own tickets; attachments are limited and served safely; nothing is lost between modules (the outbox); security (guarded endpoints, headers, HTTPS, CSP, rate limits); it can be observed (logs, traces, health checks); it installs from the documents and restores from a backup; sign-in keys are encrypted at rest. For example, `A_restart_mid_breach_escalates_once` keeps the first one true.

**2. Why does the first Admin's setting get removed from `.env` after the first sign-in?**
A password typed once into a file should not stay there. The setting only creates the first Admin when the database has no users, and the app logs a warning when it is still set after users exist.

**3. Why is the default for retention "forever", and why should you decide anyway?**
Deleting people's data must not start by surprise, so it is off until an Admin turns it on. Keeping it forever is itself a decision, and the law where you work may ask for a limit.

**4. What do `/health/live` and `/health/ready` each tell you?**
`/health/live` says the process is up. `/health/ready` says the database answers and the outbox is not stuck.

**5. What happens, in order, when you upgrade?**
Pull the new files, take a backup if the upgrade has migrations, and run `podman compose up -d --build`. The `migrate` container applies what the database has not had, and the app restarts after it succeeds.

**6. Why do we not call the "not built" list a failure?**
Every installation finds one more thing it needs. A list of what is not built, why, and when you would build it is a plan.

**7. When would you add load testing, and what do the tools usually find first?**
When you expect an order of magnitude more people than the design was for, or before promising a response time to a customer. The first finding is usually a missing index.

**8. Why is a restore on a different machine a better test than one on the server itself?**
The real disaster is the server being gone. On another machine, nothing from the old one is there by accident, so it proves the backup and the files are enough.

**15. Why do the integration tests run as `yasda_app` and only the migration and seed step as `yasda_owner`?**
So development and tests behave like production. If a query, function or migration produces something the app role cannot use, a test fails long before a server does. A test database where every login can do everything hides permission mistakes.

**16. What does `IModuleDatabase.MigrateAsync` take now, and why a connection string and not the app's `DbContext`?**
The owner's connection string. The app's injected `DbContext` is built on the app's own login, which cannot change the schema. A string lets each module open a context as the owner for the migration and the seed, the same kind of value `dotnet ef` and the migration bundles take.
