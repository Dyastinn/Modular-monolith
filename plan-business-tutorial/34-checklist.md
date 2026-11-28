# Lesson 34 — The Production Checklist: What "Done" Means

Good day, developer! This is the last lesson, and there is almost no new code in it. We built a service desk: tickets, SLAs, a knowledge base, reports, security, a deployment. Today we ask the questions a careful person asks before they trust it: what exactly does "done" mean, what do I do on the first day of a new installation, how do I keep it healthy, and what did we *not* build? Writing these down is part of the work, because a product you cannot hand over is a product only you can run. It takes about an hour. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **A definition of done** | Eight promises YASDA makes, each with the lesson that built it and the test that keeps it |
| **A first-day checklist** | What an administrator does, in order, on a new installation |
| **A routine** | How to upgrade, how to look at its health, and when to restore |
| **An honest list** | What is not built, why, and when you would build it |

## Why we build it this way

### The pain: "it works" is not "it is finished"

A feature that works in the demo can still be a risk in production. The SLA clock that stops when the server restarts. The report nobody can open without seeing another team's numbers. The backup nobody has ever restored. Each of these *worked*. None of them was done.

### The fix: a definition of done that can be checked

We wrote ours down at the very start of the course, and every lesson since has been paying it off. "Done" is a short list of promises, and each one is something a test can fail.

### Now, let's be honest about the cost here

- **A checklist is only as good as its last use.** The first-day list below is correct today. Run it on a fresh machine every time you change something it mentions.
- **Done is a moving line.** Every installation finds one more thing it needs. The list of what is not built is not a failure, it is a plan.
- **We have not tested everything at scale.** Nothing in this course measured how YASDA behaves with a hundred thousand tickets or a thousand people at once. Step 4 says when you would.

## 1. The eight promises

Each promise is a sentence you can say to the person paying for the service desk, with the lesson that built it and the test that will tell you when it stops being true.

| # | The promise | Built in | What keeps it true |
|---|---|---|---|
| 1 | **SLA clocks survive a restart.** Deadlines are rows, a scheduler finds the breaches, and pausing while we wait on the requester really stops the clock | [24](24-clocks.md), [25](25-breaches.md) | `A_restart_mid_breach_escalates_once` and the clock's unit tests |
| 2 | **Requesters see only their own tickets**, proven by API tests, not hidden on a screen | [08](08-queues.md), [09](09-take-a-ticket.md), [11](11-replies-and-notes.md) | The ticket isolation tests and [the security matrix](32-security.md) |
| 3 | **Attachments** are limited in size and type, stored outside the web root, and downloaded with safe headers | [28](28-attachments.md) | `A_program_renamed_to_png_is_refused` and the download header test |
| 4 | **Nothing is lost between modules.** Cross-module reactions go through a transactional outbox | [13](13-events-outbox.md) | The outbox tests, including a failing message that is parked |
| 5 | **Security.** Every endpoint guarded, headers, HTTPS, a Content-Security-Policy, rate limits | [32](32-security.md) | The endpoint by role matrix, the header tests, `Too_many_sign_in_attempts_get_429` |
| 6 | **You can see what it is doing.** Logs, traces and metrics, `/health/live`, `/health/ready`, a trace id in every answer | [15](15-observability.md) | The health and trace-id tests |
| 7 | **It installs from the documents alone**, and it can be put back from a backup | [33](33-deploy.md) | The restore test, and the first-day checklist below |
| 8 | **Sign-in keys are encrypted at rest** with a certificate | [32](32-security.md) | The application refuses to start without one |

Two more promises are not in the table because they are not about a single feature. **No shortcut is left.** A lesson may start with a simpler version to teach an idea, and a later lesson replaces it. If you ever find a "for now" in this codebase, that is a bug in the course, not a feature. **The code and the lessons agree.** The reference build is the product, and every lesson's code is the build's code.

## 2. The first day of a new installation

You have a server, the files from [deploy/compose](../course-validation/business/deploy/compose/), and a domain name. In order:

**Before you start the app**

1. **A domain name** that points at the server, and ports 80 and 443 open to it. Put the name in `YASDA_DOMAIN`.
2. **Every password made with `openssl rand -hex 24`**, in `.env`, with `chmod 600`.
3. **The data-protection certificate** made, with its password in `.env`, and `secrets/dataprotection.pfx` readable by the app (lesson 33 says how).
4. **The first Admin's** email and a long password in `INITIAL_ADMIN_EMAIL` and `INITIAL_ADMIN_PASSWORD`. **`APP_PUBLIC_URL`** set to the address people will type.
5. **Mail**: the `SMTP_*` settings of your mail provider. Without them, mail goes to the log, and nobody is told about their tickets.

**Start it**

6. `podman compose up -d --build`. Read `podman compose logs migrate`: all four schemas, ending in "All schemas are up to date."
7. `curl https://YOUR-DOMAIN/health/ready` answers `Healthy`.
8. **Sign in as the Admin, change the password, then remove `INITIAL_ADMIN_*` from `.env`** and run `podman compose up -d` again.

**Teach it about your organization** (each is a screen an Admin or team lead already has)

9. **Business hours** (lesson 23): the time zone, the open hours of each day, and a holiday list for your country. Every deadline is counted in these.
10. **SLA policies** (lessons 14 and 27): the numbers for each priority. The installation starts with sensible defaults, so change them to what you promise, not what the software suggests.
11. **Teams and categories** (lessons 17 and 18): who answers what. A ticket nobody has routed waits in "No team".
12. **People** (lesson 16): an account for each agent, team lead and KbEditor, in their roles, in their teams.
13. **Attachments** (lesson 28): the size limit and the kinds of file you accept. Decide on ClamAV.
14. **Automatic rules** (lesson 26): which of close, remind and cancel you want, and **how long you keep closed tickets** (lesson 32). The default is forever. Check what the law asks of you where you work.
15. **Knowledge base** (lessons 20, 21, 30): write the first five articles, so the suggestions on the new-ticket page have something to suggest. Set how many months an article may go unreviewed.

**Make it safe to depend on**

16. **Check that the first backup file appears** in `backups/` after the night, and **copy that folder off the server** on a schedule.
17. **Restore a backup on a different machine** and look at a ticket with a file. Do it once, now.
18. **Point `OTEL_EXPORTER_OTLP_ENDPOINT`** at whatever collects your logs and traces, if you have one, and set an alarm on `/health/ready` from outside.

If every line is ticked, you have an installation you can leave alone.

## 3. The routine

**To upgrade:** pull the new files, then run `podman compose up -d --build` from the same folder. The `migrate` container runs first and applies only what the database has not had; the app restarts after it. Before an upgrade that has migrations in it, make a backup by hand: copy the most recent files out of `backups/`, or run the backup service once. Read the migration's `Down` method before you ever need it, so you know what rolling back means.

**To look at its health:**

| Where | What it tells you |
|---|---|
| `/health/live` | The process is up |
| `/health/ready` | The database answers and the outbox is not stuck |
| `podman compose logs api` | What the app is doing, with a correlation id on every line |
| The "Sign-in log" screen (lesson 16) | Who tried to get in, and who was refused |
| `backups/` | A new pair of files every night |

**To restore:** `./restore.sh backups/yasda-DATE.dump`, from `deploy/compose`. You lose what was saved after that backup. That is the point of the sentence.

**When something fails, in this order:** look at `/health/ready`; read the log around the time (the trace id from an error page finds every line of that request); check the outbox is draining (the ready check says so); and only then think about restoring.

## 4. What is not built

An honest list, in the order you would probably need them.

| Not built | Why not yet | When you would build it |
|---|---|---|
| **Inbound email** (a ticket made from a mail someone sends) | It needs a mail library and a mailbox to read, and a way to match a reply to a ticket. Outbound mail, which we have, is a much smaller job | When people will not use the portal and keep mailing the help desk |
| **Live updates** (a queue that changes without a reload) | It needs a push channel (SignalR) and a decision about what to push | When agents sit watching the queue |
| **A rich-text article editor** | It brings a JavaScript editor, an HTML sanitizer and a stricter CSP, the biggest cross-site scripting risk in the product. Plain text is safe and enough for a start | When articles need images and formatting, and you have time to test the sanitizer |
| **A satisfaction survey** (rate a closed ticket) | It is a feature, and the reports are where it would show up | When you want to measure the service from the requester's side |
| **Assets** (which computer, which license) | A different product shape: a catalog and relations to tickets | When tickets are mostly about "this machine" |
| **More automatic rules** (assignment, escalation by keyword) | We built the three with the biggest effect, plus retention | When agents repeat the same manual step every day |
| **Single sign-on** (use the company's accounts) | A real project with its own risks; ASP.NET Core Identity does passwords well | When the company already has an identity provider and wants one login |
| **Failover** (two copies, no downtime) | Compose on one server is a deliberate simplification | When an hour of downtime costs more than a second server and the work of running it |

**Load testing** is the one the second lesson of the course promised to come back to. Nothing here measured how YASDA behaves under a hundred thousand tickets or a thousand people at once. You would add it when you expect an order of magnitude more than the few hundred people it was designed for, or before you promise a response time to a customer. Tools like k6 or NBomber send many requests at once and report what slows down. The first thing they usually find is a missing index.

## 5. Prove it: the whole thing, from nothing

The strongest proof that a project is done is the one where you start from nothing. Do it once:

```bash
git clone <your repository> yasda-fresh
cd yasda-fresh/course-validation/business
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
```

A clean clone builds with no warnings and every test passes: the unit tests, the architecture tests, the integration tests (which start their own PostgreSQL), and the browser tests when you point them at a running app (lesson 06). Then, on a machine with nothing but Podman, follow section 2 line by line, and do not skip the restore.

### Do the tests notice a broken rule?

Passing tests say the rules work. They do not say the tests would *notice* if a rule broke. Lesson 12 taught the tool for that, **Stryker.NET**, and ran it on the Tickets domain. Three more domains have rules worth the same question: Identity (accounts and teams), Sla (the clock and the calendar) and Knowledge (the article's life). Identity's file arrived with its unit tests in lesson 16; Sla and Knowledge get theirs now. Each is the same small file next to its unit tests, naming the project, the Domain folder to mutate, and the file of error texts to leave alone (a mutated sentence is not a broken rule):

```json
// tests/Yasda.Modules.Sla.UnitTests/stryker-config.json
{
  "stryker-config": {
    "project": "Yasda.Modules.Sla.csproj",
    "test-runner": "mtp",
    "mutate": [ "**/Domain/**/*.cs", "!**/Domain/SlaErrors.cs" ],
    "ignore-mutations": [ "string" ],
    "reporters": [ "progress", "html", "cleartext" ],
    "thresholds": { "high": 90, "low": 80, "break": 75 }
  }
}
```

The Knowledge file is the same with its own project and errors file (`Yasda.Modules.Knowledge.csproj` and `KnowledgeErrors.cs`). Both ignore string mutations, because those domains build more text than their rules depend on. `"break": 75` means the run *fails* when fewer than 75 in every 100 mutations are caught, so a drop in test quality stops the build instead of drifting. Run each from its test folder:

```bash
cd tests/Yasda.Modules.Sla.UnitTests
dotnet stryker
```

It takes minutes, which is why the pipeline runs it only on request. Add the three (Identity's has never had a step) to the mutation job of `ci.yml`, after the Tickets step of lesson 12, each in its own working directory:

```yaml
# .github/workflows/ci.yml (added to the mutation job, after the Tickets step)
      - run: dotnet stryker
        working-directory: course-validation/business/tests/Yasda.Modules.Identity.UnitTests
      - run: dotnet stryker
        working-directory: course-validation/business/tests/Yasda.Modules.Knowledge.UnitTests
      - run: dotnet stryker
        working-directory: course-validation/business/tests/Yasda.Modules.Sla.UnitTests
```

(If your workflow keeps the solution at the repository's root, as lesson 12's does, drop the `course-validation/business/` part of each path.) When this was written, Sla scored 92.8 % and Knowledge 99.2 %. Open the HTML report for a mutant that **survived**: it names the exact line and the change that no test noticed. Each survivor is either a missing test, or code that does nothing.

A test you have never seen fail proves nothing, and a deployment you have never rebuilt is a hope. If any line of this lesson did not work on your machine, the lesson is wrong, and that is worth fixing in the lesson, not only on your machine.

## Mistakes to avoid

- Calling something done because it works in the demo. Ask what a test would say, and what happens after a restart.
- Skipping the restore because the backups look fine. A backup you have not restored is a hope.
- Leaving `INITIAL_ADMIN_*` in `.env` after the first sign-in.
- Leaving the default retention (forever) without having decided. It is a decision either way.
- Keeping the backups only on the server they protect.
- Adding a feature from the "not built" list because it sounds useful, with no person asking for it.
- Treating this checklist as finished. Add a line every time an installation teaches you one.

## Let's run it!

There is nothing new to run, and that is the point. Take the checklist in section 2, and a machine you can wipe. Do the whole thing, then tear it down and do it once more from the files alone. The second time should take under an hour, and the third time you will know why each line is there.

## Let's check!

1. Name the eight promises, and say which test keeps one of them true.
2. Why does the first Admin's setting get removed from `.env` after the first sign-in?
3. Why is the default for retention "forever", and why should you decide anyway?
4. What do `/health/live` and `/health/ready` each tell you?
5. What happens, in order, when you upgrade?
6. Why do we not call the "not built" list a failure?
7. When would you add load testing, and what do the tools usually find first?
8. Why is a restore on a different machine a better test than one on the server itself?

And that's where this course ends. You started with an empty folder and a laptop. You now have a modular monolith with a real database, a transactional outbox, SLA clocks that count only open hours, a knowledge base with a review, attachments, search, reports, a locked-down API, and a way to put all of it on a server and back again. More than the code, you have the reasons for it: why each wall is where it is, why each test failed once, and what each choice cost. Take those with you to the next project. Good luck, developer!

---

← [Lesson 33 — Deploying with Podman: all of YASDA on one server](33-deploy.md)
