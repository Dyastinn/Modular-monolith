# Roadmap history — finished milestones and the log

Moved out of [ROADMAP.md](ROADMAP.md) so the plan stays short. Nothing here is open work: read it when you
need to know why or how something finished was done. The text is unchanged from the roadmap.

---

## Finished milestones

### M0 — Rules & plan ✅
- [x] Rewrite [CLAUDE.md](CLAUDE.md) for the new stack and production bar
- [x] This roadmap

### M1 — Foundation swap (existing features, new plumbing) ✅ code · ✅ lessons
Goal: the current Sales/Inventory features behave exactly as before, on the new stack. Tests stay green.
- [x] Spike: `martinothamar/Mediator` 3.0.2 and `internal` handlers in another assembly → generator in the
      host fails with `CS0122`; **works when the module grants `InternalsVisibleTo("Erp.Api")`**. Adopted.
- [x] Spike: `dotnet ef` works with `internal` DbContexts via an internal `IDesignTimeDbContextFactory`;
      migration history table per schema
- [x] Merge builds: `business-phase15` code copied over `business`; `business-phase15` removed
- [x] Identity extracted from `Erp.Api/Auth` into `Erp.Modules.Identity` (brought forward from M3)
- [x] `Erp.Modules.Inventory.Contracts` holds `IStockReservation`; Sales references only that
- [x] Hand-rolled mediator replaced by `martinothamar/Mediator`; logging + validation behaviors ported
- [x] PostgreSQL + EF Core: per-module DbContext, value converters for ids/`Money`/`Quantity`, owned order lines
- [x] Handlers use the DbContext directly (no repositories); explicit transaction only where a contract joins in
- [x] Shared connection (`ISharedConnection`) so Inventory joins Sales' transaction — proven by a rollback test
- [x] Reads: Dapper + SQL functions shipped by migration `AddReadFunctions`; `DatabaseInitializer` deleted
- [x] Concurrency: `xmin` row version on aggregates (+ root touch for line-only edits, with a test); atomic
      `ExecuteUpdate` for stock reservation (race test)
- [x] Refresh-token rotation race closed (`revoked_utc` concurrency token → treated as reuse)
- [x] Cross-schema FKs to `identity.app_user` removed
- [x] AwesomeAssertions; every package license checked;
      [THIRD-PARTY-NOTICES.md](course-validation/business/THIRD-PARTY-NOTICES.md)
- [x] Patched transitive versions pinned (`CentralPackageTransitivePinningEnabled`)
- [x] Architecture tests for the boundary rules (6)
- [x] Errors are RFC 9457 `application/problem+json` with a `traceId`
- [x] Unhandled domain events removed (only `SalesOrderApproved`, which has a handler); MSG0005 stays on

### M2 — Production bar on existing scope ✅ code · ✅ lessons
- [x] Transactional outbox: `OutboxInterceptor` (same SaveChanges) + `OutboxDispatcher` (background,
      `FOR UPDATE SKIP LOCKED`, retries, at-least-once); handlers no longer publish
- [x] OpenTelemetry logs/traces/metrics (OTLP when configured), `X-Trace-Id` header, `traceId` in errors,
      `/health/live` + `/health/ready`, `TelemetryBehavior` (span + duration metric per command/query)
- [x] Aspire AppHost (dev-only dashboard; no Docker) — verified it starts the API and the dashboard
- [x] Credit exposure counts orders awaiting approval; submit locks the customer row (`FOR UPDATE`)
- [x] Approval workflow: ≤ ₱50,000 auto-approved on submit; above → manager approval; creator can't approve
      own order; reject with reason releases stock; cancel reverses charge and releases stock
- [x] **Auth moved to ASP.NET Core Identity** (user request): login/refresh/cookies/lockout/password policy from
      the library; custom JWT + refresh-token code deleted; `/auth/register` blocked; data-protection keys in
      PostgreSQL; sign-out-everywhere via security stamp. Forced 90-day password expiry dropped (NIST SP 800-63B)
- [x] Rate limiting (per user/IP; strict per-IP on `/auth`), HTTPS redirection + HSTS, security headers, CORS
      from config, no `Server` header
- [x] Least privilege: `deploy/postgres/create-roles.sql` (`erp_owner` migrates, `erp_app` rows only);
      verified — full integration suite passes as `erp_app`, and `erp_app` cannot DROP/CREATE/ALTER
- [x] Search count is a separate function, so a page past the end reports the real total
- [x] Found and fixed: `Money` deserialised as ₱0 from the outbox (`[JsonConstructor]`), caught by a new test
- [x] Code comments trimmed to the non-obvious *why* (user request)

### M3 — Complete Sales, Inventory, Identity ✅ code · ✅ lessons (14–17)
- [x] User management: admin creates (temporary password, must change), edits role, disables, resets
      password; `StaffAccountRules` (no self-disable, no self-role-change, keep the last admin); six roles
- [x] `ErpSignInManager`: disabled users can't sign in; every password attempt in `identity.sign_in_attempt`
- [x] MailKit `IEmailSender<AppUser>`; with no `Smtp:Host` the mail is logged (development)
- [x] Quantities `numeric(18,3)` with units of measure (`Quantity` value object, `AllowsFractions` per item)
- [x] Customers maintenance (TIN, address, terms, block); item catalog owned by Inventory, Sales keeps a copy
      via `ItemCatalogChanged`; price list and categories; audited stock adjustments and movement history
- [x] Shipping: Inventory ships, Sales marks shipped through `ISalesOrders` (Sales.Contracts), one transaction
- [x] Who sees which orders: **decided** — a SalesRep sees only their own; everyone else sees all; another's
      order is a 404 (`SalesOrder.CreatorFilterFor` / `IsVisibleTo`, `p_created_by` in the SQL functions)
- [ ] Warehouses: out of scope for this release (one warehouse); listed in lesson 24

### M4 — Blazor front end ✅ code · ✅ lessons (built along the way, from lesson 01)
- [x] `Erp.Web` (WASM + MudBlazor 9.12) hosted by `Erp.Api` (`MapStaticAssets` + `MapFallbackToFile`); API
      under `/api`; cookie sign-in via `CookieAuthenticationStateProvider`; role-aware navigation
- [x] Screens for every feature: orders (create/edit/submit/approve/reject/cancel/ship), customers, price
      list and categories, items and stock, shipments, suppliers, purchase orders and receiving, invoices,
      payments, aging, users, sign-in log, change/forgot password
- [x] Two CSPs (strict for `/api`, Blazor-compatible for pages, no inline scripts); API keys removed (a key in
      a browser app is public)
- [x] Playwright UI tests (3) against a running app
- [ ] Two-factor sign-in: not built; listed in lesson 24

### M5 — Purchasing ✅ code · ✅ lesson 18
- [x] Suppliers; purchase orders (draft → admin approval, never the buyer → sent → partial/complete receipt →
      closed short or cancelled); receiving through `IStockReceiving`; `IItemCatalog` for item details

### M6 — Invoicing ✅ code · ✅ lessons 19–21 (BIR registration is the business's step)
- [x] Invoice issued from `ShipmentRecorded` (idempotent issuer), gap-free numbers (counter row in the
      transaction), void with reason + reissue, PDF (PDFsharp-MigraDoc **6.2.4**, the last MIT release; 6.5+
      is AGPL — pinned; kept by user decision 2026-11-06)
- [x] BIR RR 7-2024 alignment (2026-11-06): tax regime and rate, company details and BIR permit in the
      `company_profile` table with a Company and tax page (2026-11-07, user decision: business data, not
      configuration); each invoice keeps a copy of the seller; shipping refused until the profile is complete; VATable / zero-rated /
      VAT-exempt per item, snapshotted on order and invoice lines; stored breakdown; TIN statement with branch
      code; title must contain "Invoice"; REPRINT from an atomic print counter; PTU/ACCN, series range and date
      issued in the footer
- [x] Payments and payment voids; `PaymentRecorded`/`PaymentVoided` applied by Sales exactly once
      (`applied_payment` inbox); receivables aging by as-of date; overdue filter
- [ ] ⚠️ BIR registration (CAS) and a tax adviser's review of the printed invoice: the business's step (lesson 24)
- [x] Senior citizen / PWD discounts (Sec. 6(B.18)), 2026-11-07: programs table (SC/PWD seeded), per-item
      eligibility, VAT exemption then 20% on the order, one shared calculation so the invoice equals the order,
      ID and signature block on the PDF (lesson 21)
- [x] Creditable withholding tax and BIR Form 2307, 2026-11-07: tax withheld on payments settles the invoice;
      certificates recorded per customer and quarter; withheld / certified / missing report (lesson 20)
- [ ] The seniors' 5% basic-necessities discount (weekly cap, purchase booklet): not built; listed in lesson 24

### M7 — Packaging & install ✅ code · ✅ lessons (22–24) · ⚠️ Docker not run here
- [x] Data-protection keys encrypted with a certificate; app refuses to start in Production without one
      (verified with an OpenSSL `.pfx`: stored keys show `encryptedSecret`)
- [x] Docker (main path): multi-stage `Dockerfile` (`app` + `migrate` targets), Compose (db with initdb roles,
      migrate, api, Caddy for HTTPS, nightly `pg_dump` backup), `.env.example`, secrets folder. ⚠️ **Not run:
      Docker isn't installed on this machine** — shell scripts pass `sh -n`, the Linux bundle cross-builds
- [x] First-run admin; migration bundles; backup and restore drill; production checklist with "not built yet"

### M8 — Tests in every lesson, and Podman ✅ code · ✅ lessons (decided and done 2026-11-12/13) · ⚠️ `podman compose up` not run

Goal: the reader proves every lesson works before moving on, learns to hunt for edge cases, and learns
containers when they've felt the need for them. Course becomes **25 lessons**:

| New # | Lesson | Was |
|---|---|---|
| 01 | Solution setup (no tests: setup only) | 01 |
| **02** | **Testing** (new): why we test; setting up the test projects; *using* them | — |
| 03–11 | Mediator · Domain model · Database · Sign-in · Create an order · Find orders · Submit · Approve, reject, cancel · Update an order | 02–10 |
| **12** | **Containers and CI** (new): Podman, dev database into a container, Testcontainers, GitHub Actions | — |
| 13 | Events and the outbox | 11 |
| — | (old 12 Testing is split across the lessons below) | 12 |
| 14–23 | Observability · Customers · Users and email · Item catalog · Shipping · Purchasing · Invoicing · Payments · Special discounts · Security hardening | 13–22 |
| 24 | Deploying with Podman (Compose; the same files run on Docker) | 23 Docker |
| 25 | Production checklist | 24 |

Each lesson shows the tests that teach something new in full, then a table of every edge case (test name + why
it matters). Every test exists in the reference build.

**Build up, then refactor (user decision).** Lesson 05 installs PostgreSQL normally, and lessons 05–11 run the
integration tests against a local `erp_test` database dropped at the start of each run. Lesson 12 names the
pain (leftover data, a teammate on another PostgreSQL version, a CI machine with no database), installs
Podman and says why Podman (free on every OS incl. Podman Desktop on Windows/Mac, rootless, no root daemon,
Apache-2.0, OCI images Docker can also run), moves the dev database into a `postgres:18` container, and
refactors the test factory to Testcontainers (before → after; `DropDatabase` goes). **Compose stays the
deployment format**, run with `podman compose` (docker-compose v2 as provider, Apache-2.0) and unchanged with
`docker compose`; the `Dockerfile` builds with `podman build` or `docker build`. Quadlet was considered and
dropped: Podman-only.

**Test kinds and where each is first set up and explained**

| Kind | Tool (license) | Introduced in |
|---|---|---|
| In-memory API tests | xUnit 2.9.3, AwesomeAssertions, `WebApplicationFactory` | 02 Testing |
| Unit tests (validators) | xUnit `[Fact]`/`[Theory]` | 02 (basics), 03 (validators) |
| Architecture tests | reflection over assemblies, no extra package | 03, grows in 04, 10, 13 |
| Domain unit tests | xUnit | 04 Domain model |
| Property-based tests | FsCheck.Xunit 3.6.0 (BSD-3) | 04 (`Money`, `Quantity`); again 20–22 for tax math |
| Integration tests on real PostgreSQL | local `erp_test` database | 05 Database |
| Browser tests | Microsoft.Playwright (MIT) | 06 Sign-in |
| Concurrency / race tests | `Task.WhenAll` | 09 Submit |
| Coverage | coverlet.collector 10.1.0 (MIT) + report | 11 Update an order |
| Mutation testing | Stryker.NET 5.1.0 (Apache-2.0), dotnet tool | 11 |
| Containers for tests | Testcontainers.PostgreSql 4.16.0 (MIT) on Podman (Docker works too) | 12 Containers and CI |
| CI | GitHub Actions; first Git/GitHub use in the course | 12 |

Lesson 02 also teaches *using* tests: `dotnet test`, `--filter`, `dotnet watch test`, the test explorers (VS
Code C# Dev Kit, Visual Studio, Rider), reading a failure, debugging one test, Arrange/Act/Assert, naming
(`Blocked_customer_cannot_order`), `[Fact]` vs `[Theory]`, "make it fail once", and an edge-case checklist
(empty, zero, negative, one, many, max, boundary ±1, duplicate, wrong role, someone else's data, twice in a row,
at the same time, after the state changed).

**Per lesson (new numbers) — what the tests prove (✚ = edge case to add; the rest exist)**

| # | Lesson | Tests |
|---|---|---|
| 01 | Solution setup | none |
| 02 | Testing | host starts; `/` and a deep link serve the app; unknown `/api/...` is 404, not HTML ✚; `/api` with trailing slash ✚; static asset 200 ✚ |
| 03 | Mediator | Ping handler; validator `[Theory]` (empty, whitespace, max length ±1) ✚; invalid request → 400 problem details with `detail` ✚; internal validator actually runs (`includeInternalTypes`) ✚; arch: IVT only to host + tests, a module exposes only its entry class |
| 04 | Domain model | existing Sales rules; ✚ `Money` rounding at the ₱0.005 boundary and `numeric(18,2)` max; ✚ `Quantity` 3-decimal boundary; ✚ credit exactly at the limit (allowed) vs +₱0.01; ✚ category cap exactly at the cap; ✚ approval threshold exactly ₱50,000 vs ₱50,000.01; ✚ same item merged then over the cap; properties: Money sums never drift a centavo, Quantity never negative; arch: domain depends on no data access or web |
| 05 | Database | test factory on `erp_test`; ✚ migrations apply on an empty database; ✚ seed is idempotent (run twice); ✚ value converters round-trip ids, `Money`, `Quantity`; ✚ snake_case names; ✚ history table per schema |
| 06 | Sign-in | wrong password 401; ✚ unknown email 401 with the same body; `/register` blocked; lockout after 5 (throwaway user); ✚ lockout ends after the window; refresh; ✚ refresh with a revoked token; sign out everywhere; ✚ anonymous `/api/*` → 401, not a redirect; ✚ cookie and bearer both accepted; Playwright: ✚ sign in, ✚ wrong password shows the message |
| 07 | Create an order | ✚ number and date from a fixed `IClock`; ✚ unknown customer/item → 404; ✚ zero/negative/4-decimal quantity → 400; ✚ 0 lines and over the line limit; ✚ duplicate item lines merged; ✚ wrong role → 403; ✚ document numbers unique under parallel creates; Playwright: ✚ create an order |
| 08 | Find orders | ✚ paging: page 0, negative, size 0, over the max, past the end (real total — exists); ✚ search text with `%`, `_`, `'` matches literally; ✚ case-insensitive; rep sees own only (exists), ✚ another's order by id → 404; ✚ empty result → total 0 |
| 09 | Submit | race for the last units; rollback joins the caller's transaction; ✚ submit twice; ✚ insufficient stock → 422, nothing reserved; blocked / over credit (✚ exact boundary) → 422; ✚ someone else's draft → 404 |
| 10 | Approve, reject, cancel | existing workflow tests; ✚ every illegal transition as a `[Theory]`; ✚ empty/whitespace reason; ✚ stale version → 409; ✚ two managers approve at once → one wins, charged once; arch: module → others' Contracts only, contracts reference no module, only the host references shared infrastructure |
| 11 | Update an order | lost update (exists); ✚ editing a submitted order refused; ✚ line-only edit bumps the root version; ✚ remove all lines → 400 · **coverage report; mutation run on the Sales domain, surviving mutants killed** |
| 12 | Containers and CI | factory refactored to Testcontainers; ✚ two runs in parallel don't collide; ✚ suite passes on a fresh container with no local PostgreSQL; ✚ CI run on GitHub Actions |
| 13 | Events and the outbox | round trip, delivery (exist); ✚ handler runs once when delivered twice; ✚ failing handler retried, then parked; ✚ crash between save and dispatch → still delivered; ✚ rollback writes no outbox row; arch: every event has a handler |
| 14–25 | (old 13–24) | existing tests kept, plus: 14 ready fails when the database is down ✚; 15 TIN/terms boundaries ✚; 16 reset-password token reused ✚; 17 duplicate name → 409 ✚; 18 ship twice ✚, ship more than reserved ✚; 19 over-receipt ✚; 20 invoice numbers gap-free under concurrency ✚, VAT properties ✚; 21 void a payment twice ✚, aging day boundaries 30/31 ✚; 22 property: invoice total = order total ✚; 23 rate limit → 429 ✚, `erp_app` cannot DDL (inside the container ✚); 24 first run, and the whole stack verified with `podman compose` ✚ |

**Work order (code first):** (1) edge-case tests per lesson in the reference build, each made to fail once,
suite green on a local PostgreSQL; (2) Testcontainers on Podman, FsCheck, coverlet, Stryker, GitHub Actions;
(3) deployment verified with `podman compose` on this machine (retires "Docker path not executed");
(4) lessons: new 02 and 12, renumber, split old 12, convert old 23 to Podman, each lesson's tests section and
edge-case table, ANSWER-KEY, GLOSSARY, README, 00-START-HERE, 00b (Podman Desktop on Windows). Open: Ryuk under
rootless Podman; rootless Caddy on ports 80/443 (`net.ipv4.ip_unprivileged_port_start`); restart on boot
(`podman-restart.service` + linger).

### L — Lessons ✅ (all milestones)
Rewritten 2026-11-06 into one start-to-finish course; 2026-11-12 (M8) grew to **25 lessons**: a new 02 Testing and
12 Containers and CI, old 02–11 → 03–13 around them, old 12 Testing split up, old 13–24 → 14–25. The interface is built
along the way (user decision): lesson 01 creates the Blazor app, lesson 06 signs in through it, and every feature lesson
adds its screen. Every lesson from 02 proves itself with tests.

| # | Lesson | Introduces | Refactors (before → after) | Tests (M8) |
|---|---|---|---|---|
| 01 | Solution setup | slnx, CPM, 4 projects; `Erp.Web` (WASM, MudBlazor), host serves it (`MapStaticAssets`, fallbacks), `/api` group | — | — |
| 02 | Testing | test project, `CustomWebAppFactory`, `public partial class Program`, `PrivateAssets` on the Erp.Web reference | — | xUnit, AwesomeAssertions, `WebApplicationFactory`; host routing tests (13); test habits; edge-case checklist |
| 03 | Mediator | Mediator, FluentValidation, Carter, behaviors, IVT Erp.Api; Ping slice + Ping page; unit + architecture test projects | — | first unit tests (Ping), first architecture tests (3) |
| 04 | Domain model | Entity/AggregateRoot/DomainException, Roles (3), Money (rounding), Quantity (decimal), Customer (+Block), ItemCategory, SalesItem, SalesOrder (`SetLines`, built aside then swapped), domain unit tests; FsCheck | — | boundary + status-transition theories, FsCheck properties, 2 architecture tests |
| 05 | Database | PostgreSQL, EF Core per module, `IModuleDatabase`, seed (items with explicit ids) | — | test DB `erp_test` (dropped per run), collection, Dapper in tests, `DatabaseTests` (schemas, snake_case, no cross-schema FK, idempotent seed, round trip) |
| 06 | Sign-in | Identity, `ICurrentUser`, `/api/auth/me`, sign out everywhere; Components.Authorization, `CookieAuthenticationStateProvider`, `[Authorize]` everywhere, Login, account menu | App.razor `RouteView` → `AuthorizeRouteView` | signed-in clients, throwaway users, `AuthTests` (12), Playwright project + sign-in tests |
| 07 | Create an order | `IClock`, `NotFoundException`, `DocumentNumber`, `ResolveLinesAsync`, `ValidQuantity`, `SalesRoles.Sellers`, problem details (+`BadHttpRequestException`), Swagger; `ApiClient`, snackbar, Roles link into Erp.Web, id-based order form | delete Ping | validator tests, `SalesOrderWorkflowTests`, `SalesOrderEdgeCaseTests`; `UseStatusCodePages` |
| 08 | Find orders | Dapper, `IDbConnectionFactory`, `PagedResult`, paging rules, SQL functions (orders, customers, price list), visibility (`CreatorFilterFor`); Models, Format, Url, StatusChip, list/detail pages, `Tile` | order form: ids → autocompletes | search edges (found the `%` bug → `SearchText`), status names not `TryParse`, C#/SQL total agreement, parallel order numbers, every-page UI test |
| 09 | Submit | Inventory module + Contracts, `IStockReservation`, `StockService`, `GetVisibleOrderAsync`, `LockCustomerAsync`; Submit button | `NpgsqlDataSource` → `ISharedConnection` | race + rollback tests, submit edges, 3 contract architecture tests |
| 10 | Approve, reject, cancel | `SalesRoles.Managers`, `xmin`, 409; `ReasonDialog`, dialog provider, buttons, approval tile | — | two managers at once (409/422), workflow table, first UI flow |
| 11 | Update an order | update slice; edit mode of the form | `SaveChangesAsync` root touch | lost-update test; coverlet + ReportGenerator; Stryker.NET + `RulesFoundByMutationTests` |
| 12 | Containers and CI | Podman, `podman run` dev DB, Testcontainers, `IAsyncLifetime`, Git, GitHub Actions | factory: drop `erp_test` → own container | Podman, dev DB in a container, Testcontainers, Git + GitHub Actions CI |
| 13 | Events and the outbox | outbox, interceptor, dispatcher, `SalesOrderApproved` | `Money`/`Quantity` gain `[JsonConstructor]` | outbox delivered / rolled back / parked / redelivered; `Every_event_has_a_handler` |
| 14 | Observability | OpenTelemetry, health checks, Aspire | `LoggingBehavior` → `TelemetryBehavior` | health tests; one trace id in every problem body |
| 15 | Customers | customer slices, Customers page + dialog | `Customer.Create` → `Create` calls `Update` (+TIN/address/terms); `search_customers` v2 | customer edges |
| 16 | Users and email | 6 roles, AppUser fields, `StaffAccountRules`, `ErpSignInManager`, sign-in log, user slices, MailKit, user directory; admin pages, change/forgot password; `SalesRoles.Readers` | `/me` gains FullName + MustChangePassword | disabled user can't refresh; 403 vs 401 |
| 17 | Item catalog and stock | Inventory `Item` aggregate, `StockMovement`, `ItemCatalogChanged`, Sales upsert handler, price list + categories slices, 23505 → 409; items/price list pages | Inventory `Item` (stock only) → catalog; reservation guard gains `IsActive`; Mediator assemblies gain Contracts | duplicate SKU → 409; redelivery snapshot grows |
| 18 | Shipping | Sales.Contracts `ISalesOrders`, `Shipment`, ship slice, `LockOrderAsync`, Shipped status; Ship button, Shipments page | `get_sales_order` v2 | status theory gains Ship; UI flow ships |
| 19 | Purchasing | Purchasing module, `IItemCatalog`, `IStockReceiving`, `DateOnlyTypeHandler`; purchasing pages | `StockService` registered once, mapped to three interfaces | atomic receipt and line changes |
| 20 | Invoicing | `IClock.Today`, `ShipmentRecorded`, `TaxType`, `JsonStringEnumConverter`, `GetForInvoiceAsync`, Invoice, `TaxPolicy`/`TaxBreakdown`, `CompanyProfile` + `SellerDetails` + Company and tax page, Invoicing.Contracts `IInvoicingSetup` (shipping refused until the profile is complete), counter, issuer, void/reissue, print counter + REPRINT, BIR PDF (6.2.4), invoice pages | `SetPricing` + order line gain `TaxType`; `search_price_list` v2 | FsCheck tax-breakdown property; UI flow finds the invoice |
| 21 | Payments and receivables | payments with tax withheld, `AppliedPayment` inbox, aging, `WithholdingCertificate` + 2307 report; payment dialog, aging and withholding pages | Invoice → AggregateRoot; `search_invoices` v2 | payment edges; UI flow pays |
| 22 | Special discounts | `SpecialDiscount` (BuildingBlocks), `SpecialDiscountProgram` table + tab, apply/remove on draft orders, B.18 block on the PDF | `SetPricing` + line gain eligibility; order `Total` subtracts stored amounts; `get_sales_order` v3, `search_sales_orders` v2, `search_customers` v3, `search_price_list` v3, `search_invoices` v3 | discount properties |
| 23 | Security hardening | rate limits (`/api` only), HSTS, headers + two CSPs, CORS, data-protection keys in DB + certificate, least privilege, `ErpDbMigrations` | `IModuleDatabase` takes the owner connection; test factory runs `create-roles.sql` in its container | least-privilege suite inside the container; 429; DDL refused |
| 24 | Deploying with Podman | `InitialAdmin` + `FirstRunTests`, Dockerfile, Compose, Caddy, initdb, backup, `.env` | — | first run on its own container; no dev users in production |
| 25 | Production checklist | done list (incl. tax and invoices), first-day setup, restore drill, not-built list | — | test list in the done table |

⚠️ A reader's migrations and SQL files are more numerous than the reference build's (e.g. `AddCustomerDetails`,
`search_customers.v2`); the reference squashes each module to `InitialCreate` + `AddReadFunctions` with each
function at its final shape as `v1`. The resulting schema is identical.

### M9 — Best-practices alignment ✅ (decided 2026-11-13, done 2026-11-14)

Every locked decision was checked against what Microsoft and established .NET practitioners actually do, with
sources: [BEST-PRACTICES-REVIEW.md](BEST-PRACTICES-REVIEW.md). User decisions: every **Change** item is accepted;
reads keep Dapper + SQL functions; domain and integration events are split; the front end becomes a Blazor Web
App; errors gain stable, documented codes.

- [x] Spike (2026-11-13, scratch copy): FluentValidation endpoint filter with internal validators → standard
      400 problem, no exception; `Microsoft.AspNetCore.OpenApi` describes internal types, and `TypedResults`
      unions list their status codes (Microsoft: "`TypedResults` is preferred"); .NET 10 `AddValidation()`
      validates only public models in the host and **silently skips** internal ones and module endpoints;
      xUnit v3 4.0.3 + FsCheck.Xunit.v3 3.6.0 + Stryker.NET 5.1.0 (`--test-runner mtp`, preview) +
      `coverlet.MTP` 10.1.0 all work, given `global.json` opts into Microsoft.Testing.Platform
- [x] `IClock` → `TimeProvider` (+ `FakeTimeProvider` in tests)
- [x] Error codes: `ErrorCode`, one catalog per module, `DomainException(ErrorCode)`, `code` and `type` in every
      problem response; tests that codes are unique, documented and used
- [x] Domain events stay in the module; integration events in Contracts are mapped from them; the outbox delivers
      to `IIntegrationEventHandler<T>` registered by each module (no Mediator)
- [x] Mediator removed: handlers injected into endpoints, `ValidationFilter<T>` (no exception for a bad request),
      `TelemetryBehavior` removed (ASP.NET Core instrumentation covers it)
- [x] Carter removed: each module exposes `MapXxxEndpoints()` beside `AddXxxModule()`, with `MapGroup`
- [x] `NotFoundException` removed: handlers return `null`, endpoints return `TypedResults`
- [x] `InternalsVisibleTo Erp.Api` removed; architecture tests allow test projects only, check `Erp.Api` uses
      only public module types, and enforce the CQRS split (no DbContext in a query handler, no Dapper in a
      command handler)
- [x] Swashbuckle → `Microsoft.AspNetCore.OpenApi`
- [x] xUnit v3 + FsCheck.Xunit.v3 + `coverlet.MTP`; `global.json` opts into Microsoft.Testing.Platform
- [x] Build hygiene: analyzers, warnings as errors in CI, `.editorconfig`
- [x] Blazor Web App with interactive WebAssembly; `/errors/{code}` catalog page
- [x] Lessons: 03 rewritten (features, handlers, validation filter, error codes); post-office analogy moves to
      the dispatcher in 13; every feature lesson's endpoint and handler code; 01, 02, 06, 13, 14, 22 for their
      specific changes; GLOSSARY, ANSWER-KEY
- [x] Rules: CLAUDE.md §3–5, README, THIRD-PARTY-NOTICES

---

## Risks retired

- ~~**Source-generated mediator + `internal` handlers in other assemblies.**~~ Retired 2026-11-05:
  `InternalsVisibleTo("Erp.Api")` per module; an architecture test stops it spreading to other modules.
- ~~**EF tooling with internal DbContexts**~~ Retired 2026-11-05: internal design-time factories work.
- ~~**Sharing one transaction across module DbContexts**~~ Retired 2026-11-05: `ISharedConnection` +
  `UseTransaction`; `A_reservation_rolls_back_with_the_callers_transaction` proves it.

---

## Log

- **2026-11-05** — Direction changed (see Decisions). CLAUDE.md rewritten; roadmap created. Baseline
  `business-phase15`: 14 unit + 8 integration tests pass.
- **2026-11-05** — Database switched to PostgreSQL (user decision). PostgreSQL 18 installed locally via winget
  (dev superuser password `erp_dev_only`, dev only). M1 code complete on PostgreSQL: **14 unit + 6 architecture
  + 10 integration tests pass.** Lessons not yet converted.
- **2026-11-05** — M2 code complete: **22 unit + 6 architecture + 23 integration tests pass** (also as the
  least-privilege `erp_app` role). Auth switched to ASP.NET Core Identity at the user's request.
- **2026-11-06** — Lessons 00–16 rewritten for M1 + M2 in the WRITING-STYLE voice; old phase files deleted;
  glossary, answer key, foundations, PowerShell companion, resources and README rewritten. Added the
  first-run admin; 400 responses now carry a readable `detail`, and problem details declare UTF-8. Verified
  live: migration bundles, the published app in Production as `erp_app`, backup → restore onto fresh roles,
  and the PowerShell companion on PS 5.1. **22 unit + 6 architecture + 25 integration tests pass.** IIS itself
  not yet run (see [course-validation/FINDINGS.md](course-validation/FINDINGS.md)).
- **2026-11-06** — M3–M7 code complete: Identity user management + sign-in log + MailKit; Inventory catalog,
  adjustments, shipments; Purchasing; Invoicing with payments and aging; Blazor app with every screen;
  data-protection certificate; Docker deployment. API keys removed; reps see only their own orders.
  **45 unit + 7 architecture + 35 integration + 3 UI tests pass.** PDFsharp pinned to 6.2.4 (6.5 is AGPL).
- **2026-11-06** — Lessons rewritten as one 24-lesson course with the interface built from lesson 01 (user
  decision: the interface is built along with the logic). Support docs, glossary and answer key rebuilt.
  Docker and IIS paths written but not executed on this machine (see FINDINGS).
- **2026-11-06** — IIS removed (user decision: Docker only): lesson 23 (IIS) and the Windows Server 2012 R2
  runbook deleted; the checklist is now lesson 23, Docker-only. Invoicing aligned with BIR RR 7-2024 and made
  tax-configurable (see M6); PDFsharp 6.2.4 kept (user decision; 6.5+ is AGPL). Verified: the rendered PDF
  shows every Sec. 6(B) field and REPRINT on the second print. **47 unit + 7 architecture + 35 integration
  tests pass.** Sales and Invoicing migrations regenerated (pre-release squash): existing dev databases must
  be recreated.
- **2026-11-07** — Business values moved out of configuration (user decision): company profile (registered
  details, tax regime and rate, invoice title, BIR permit) in Invoicing with a Company and tax page; special
  discount programs in Sales. Added senior citizen / PWD discounts (new lesson 21; security, Docker and the
  checklist are now 22–24) and creditable withholding tax with BIR Form 2307 tracking (lesson 20). Fixed a bug
  dating from lesson 01: `ReferenceOutputAssembly="false"` stopped the host serving MudBlazor's CSS and JS; the
  reference is now normal with `Aliases` and `PrivateAssets`. **59 unit + 7 architecture + 37 integration + 3 UI
  tests pass.** Sales and Invoicing migrations regenerated again: dev databases must be recreated.
- **2026-11-12/13** — M8 (user decisions): tests in every lesson from a new lesson 02, containers on Podman from a
  new lesson 12, 25 lessons. Code first: the reference build gained edge-case, property, architecture, race and
  outbox tests; integration tests now run on Testcontainers + rootless Podman, as `erp_app` with the production
  roles script (Ryuk works rootless); coverlet, ReportGenerator, Stryker.NET (Sales domain 75% → 94%); GitHub
  Actions workflow. **The new tests found real bugs, all fixed:** `%`/`_` acted as wildcards in every search
  (`SearchText.ForLike`); `?status=99` passed validation (`Enum.TryParse` takes any number); `SalesOrder.SetLines`
  and `PurchaseOrder.SetLines`/`Receive` left the aggregate half-changed when a line was refused; a missing order
  answered an empty 404 and framework errors used another trace-id format (`UseStatusCodePages`,
  `CustomizeProblemDetails`); invoice PDFs failed on Fedora/RHEL (font paths); two tests depended on test order.
  Also: lesson 05's `SalesDbContext` listing lacked `using Erp.Shared.BuildingBlocks;`; Aspire 13.6.4 →
  13.6.5 (CVE-2026-120006). Deployment: `deploy/docker` → `deploy/compose`, `:z` mount labels for SELinux hosts,
  `GSS Encryption Mode=Disable`. Verified: images build with Podman; db + migrate + app run in Production on
  Podman; lessons 01–05 rebuilt from scratch and match their stated test counts; lesson 12's factory run on its
  own. Not run: `podman compose up` (no Compose program installed; download was declined), CI on GitHub (nothing
  pushed). **159 unit + 9 architecture + 103 integration + 6 UI tests pass** (UI against a running app on Linux
  with Playwright's Chromium).
- **2026-11-13/14** — M9, best-practices alignment (user decisions; evidence in
  [BEST-PRACTICES-REVIEW.md](BEST-PRACTICES-REVIEW.md)). Code: no mediator (endpoints call `internal` handlers
  registered by hand in `AddXModule`; each module's public surface is `AddXModule` + `MapXEndpoints`); Carter,
  Swashbuckle, `NotFoundException`, `IClock` and `TelemetryBehavior` removed; FluentValidation runs in one
  endpoint filter on `/api` (400 `ERP-0001`, no exception); `TypedResults` unions, `Microsoft.AspNetCore.OpenApi` +
  Scalar; `TimeProvider`/`CompanyTimeProvider`/`FakeTimeProvider`; domain events internal, mapped to Contracts
  integration events delivered by the outbox through `IIntegrationEventPublisher`; stable error codes (`ERP-`,
  `SALES-`, `INVENTORY-`, `PURCHASING-`, `INVOICING-`, `IDENTITY-`, numbered in the order the lessons introduce
  them) with `/api/errors` and an `/errors/{code}` page; Blazor Web App (global interactive WebAssembly, no
  prerender); xUnit v3 on Microsoft.Testing.Platform, `coverlet.MTP`, Stryker `test-runner: mtp` (94.09%, same as
  before); analyzers at `latest-recommended`, warnings as errors in CI. **Behaviour changes:** an unknown id inside
  a request body is now a coded 422 (was 404); an unknown page is the app's own 404; outbox rows now hold the
  domain event type names (`ShipmentCreated`, `InvoicePaymentRecorded`, …), so unprocessed rows from before the
  change won't deliver: drain the outbox before upgrading. Lessons: 03 rewritten as "Features" (03-mediator.md
  removed), every lesson's endpoints, handlers, registrations, codes and test output updated; lesson 20 gains
  question 9 (it was only in the answer key). **161 unit + 14 architecture + 114 integration tests pass, 8 UI
  tests pass against the running app**; lessons 01–03 rebuilt from scratch and match their counts.
- **2026-11-14** — Course and app polish (user requests). Lesson 02 now explains the kinds of tests (unit,
  integration, end-to-end, pyramid; manual, functional, regression, smoke) before showing how. Visuals: 15 new
  Mermaid diagrams in the "why" sections, 28 screenshots of the real app, a test-pyramid SVG; 14 existing sequence
  diagrams never rendered (semicolons in messages) and were fixed; every diagram was rendered with Mermaid 11 to
  check. Redesign (no gradients): a theme in `AppTheme.cs` with light and dark palettes, a deep-blue top bar,
  section headings in the menu, flat surfaces, sentence-case buttons, outlined `App*` fields everywhere, messages
  bottom-right, dark mode toggle. Fixed: the account button didn't open (MudBlazor 9's `ActivatorContent` needs the
  activator to toggle; replaced by `MudMenu`'s own button), with a UI test. Lessons 04–05 rebuilt from their text:
  six lesson bugs found and fixed (culture-sensitive parsing, a missing `using`, `WiringTests` outside the shared
  collection, CA1711 unexplained, a redundant step). **161 unit + 14 architecture + 114 integration + 10 UI tests pass.**
- **2026-11-14** — UX follow-up (user questions, checked against NN/g breadcrumb guidance and the zebra-striping
  studies): breadcrumbs on every detail/edit page (sales order, invoice, purchase order and both editors), with a UI
  test; `AppTable`/`AppSimpleTable` with subtle stripes; table cells no longer wrap and lose 16px of side padding,
  so a nine-column list fits a 1280px laptop; customer row actions moved into the "⋮" menu like Users and Items.
  Lesson 19's table pointed at lesson 10 for the editable form; it's lesson 11. **289 + 11 UI tests pass.**
- **2026-11-14** — UX pass (user request), from an audit of every screen at 1280px and 390px: lists keep their
  search, filters, page and size in the address and the breadcrumbs return to them (`ListAddress`, `ListMemory`); a
  filter change goes back to page 1 (it used to stay on a page that might not exist); tables show labelled cards on
  phones (`DataLabel`) and field rows stack (`Breakpoint.Xs`), so no screen scrolls sideways at 390px; buttons that
  send a change are disabled while it's sending (`ApiClient.Busy`); Ship, Close short and the purchase order's Cancel
  ask first; the order form, the purchase order form and the company profile ask before unsaved changes are left
  (`NavigationLock`); password fields can be shown (`AppPasswordField`). Found on the way: no lesson ever changed
  the Ship message to mention the invoice (lesson 20 now does). Two new UI tests were rewritten to need no existing
  orders, so they pass on a fresh install. **289 + 14 UI tests pass.**
- **2026-11-15** — MudBlazor and testing pass (user requests). Every table is `MudDataGrid` (no raw HTML anywhere);
  MudBlazor components are used as they are, never subclassed (the `App*` wrappers are gone: MudBlazor 9 removed
  `MudGlobal.InputDefaults`, and its migration guide lists parameters on each component first); shared behaviour lives
  in components that hold MudBlazor's (`PageHeader`, `PasswordField`, `MoneyColumn`, `Totals`, `Crumbs`) or in an
  extension method (`GridPaging.FirstPage`). Accessibility fixes found by the browser tests: a `main` landmark, a
  named breadcrumb `nav`, a live status chip, named "⋮" buttons (`AriaLabel`), announced sign-in errors, typeable
  dates. Browser tests rewritten to Playwright's rules: role-and-name locators, `Expect` everywhere, no clock waits,
  a trace kept for each failure. New guide [MUDBLAZOR.md](plan-business-tutorial/MUDBLAZOR.md), with a Playwright
  recipe for each component. Lessons 06–19 rebuilt step by step from their text (every one green); lessons 20–25,
  which build from the pattern and link the reference, checked snippet by snippet against the app. About 30 lesson
  defects fixed on the way, among them: a package lesson 07 never added, a test that needed lesson 08's endpoint,
  a dialog provider added two lessons after the first dialog, a stale error-handler line (10), a missing framework
  reference (17), `TaxRegime` defined in two places (20), xUnit v2 signatures (23, 24), culture-sensitive parsing
  (06, 09, 16, 20, 22). **289 + 14 UI tests pass.**
- **2026-11-15** — M10 started (user decisions above). Approvals: approval limits are data (company + customer),
  credit holds go to accounting, purchase orders are submitted and can be sent back, "Awaiting my approval" and
  "Approval rules" pages. Server-side sorting on six lists. `MoneyColumn` column-order bug fixed. **Sales 135,
  Purchasing 13, other unit 29, architecture 14, integration 131, browser 15/16 pass** (the dark-mode browser test
  fails only as the 16th test of a run and passes alone 3/3; most likely the sign-in rate limit, not yet
  confirmed). Integration and browser runs used a local-only workaround for the `podman exec` problem (see Risks);
  the committed test harness is unchanged.
- **2026-11-15** — Returns and credit memos. crun downgraded to 1.29.1 (no version lock, by choice): `podman exec`
  works again. On the original, unpatched harness: **unit 218, architecture 14, integration 154, browser 18/18 pass.**
- **2026-11-15** — Build squashed back to lesson 05's convention (user): no `.v2` files or extra migrations; one
  `InitialCreate` + `AddReadFunctions` per module. CSV import and opening balances. **Unit 195, architecture 14,
  integration 151, browser 18/18 pass.**
- **2026-11-15** — M10: inventory costing (moving average) and partial shipments. **Sales 142, Inventory 12,
  Invoicing 20, Purchasing 13, architecture 14, integration 136, browser 17/17 pass.**
- **2026-11-19** — **Reset to YASDA** (user decision): the ERP is replaced by an open-source service desk to leave
  every domain that needs BIR registration or permits. Tag `erp-final`; ERP modules, money types and MudBlazor
  removed; `Erp` → `Yasda`; helpdesk roles; plain-Blazor screens to DESIGN.md; MIT license. Unit 4, architecture
  14, integration 69, browser 12, all green. See ROADMAP.md Y1.
- **2026-11-20** — Screens aligned with the rewritten DESIGN.md: full token set (`--error` #B00020, 16px body, 44px
  targets, white inputs, row hover); one-line header (32px logo, one Main nav ending in Change password / Sign out;
  tagline, Account nav and `Masthead` gone; Sign out everywhere moved to Change password); current page bold
  (`NavItem`); status line beside the `h1` in `PageHeader`; Home per §4.1 (agent: Needs you now, queues; requester:
  How can we help?, Waiting on you, recent tickets); lists with counts, Apply/Clear, "Showing:", `TableBox`,
  `TimeAgo`, `PriorityText`; Detail facts line; errors page searches on submit. Lesson 01 shell updated. Unit 35,
  architecture 14 pass; integration and the browser tests not run (no container engine, and the local
  PostgreSQL rejected the configured password). See ROADMAP.md Y2.
- **2026-11-20** — "Plain, boring code" rule written into CLAUDE.md §5 (user). Allowed: `switch` expressions,
  `is X or Y`, a single ternary, a single `?.`/`??`, LINQ while it's easy to follow (`foreach` once it isn't), parallel calls
  only when they matter. Banned: nested ternaries, `?.` chains, `do … while`. Rewritten to it: `SortHeader`, `ApiClient`,
  `CookieAuthenticationStateProvider`, `Errors.razor`, the `/auth/register` filter, `ErrorCatalog.From`, the error
  catalog endpoints, `RequestValidation`, `OutboxInterceptor`, `OutboxDispatcher` (plain `while` loops),
  `TicketsDbContext.GetVisibleTicketAsync`; tests `ModuleBoundaryTests`, `ErrorCatalogTests`, `WiringTests`,
  `DatabaseTests`, `ErrorCodeTests` (same checks, loops). Build 0 warnings; unit 35, architecture 14, integration
  91 (Podman machine) and browser 19 (app on WSL PostgreSQL) all green. Y3–Y7 planned in ROADMAP.md.
- **2026-11-20** — D1 done (Step 0): `Urgent` renamed to `Critical` in the `TicketPriority` enum, `ck_ticket_priority`,
  `tickets.priority_rank.v1.sql`, the Web `Priorities` list, `PriorityText` and the tests (the Urgent note in
  `.claude/rules/blazor-ui.md` too). Tickets `InitialCreate` and `AddReadFunctions` regenerated with `dotnet ef` (squash rule;
  `AddReadFunctions` keeps its hand-written `migrationBuilder.Sql` body, which ef cannot scaffold). Dev `yasda` database dropped
  on WSL PostgreSQL and recreated by the app. Unit 35, architecture 14, integration 91 (Podman machine) and browser 19 (app on
  WSL PostgreSQL) all green. Lessons 03–11 and the `y2-done` tag still open.
- **2026-11-20** — Lesson 03 (Features) written and followed in a scratch folder built from lessons 01–02: Ping feature
  (handler, validator, endpoint), `RequestValidation` filter, `AddTicketsModule`/`MapTicketsEndpoints`, form CSS, the Ping
  page, Tickets unit tests (4), integration tests (4 more) and architecture tests (3); 23 tests green, each "make it fail once"
  step confirmed. Following found one error in lesson 01, now fixed: its `_Imports.razor` had `@using Yasda.Web.Shared`
  for a namespace that doesn't exist until later, which failed the build. Lessons 04–11 and the `y2-done` tag still open.
- **2026-11-20** — Lesson 04 (Domain model) written from the working code and followed in the scratch folder: BuildingBlocks
  (`Entity`, `AggregateRoot`, `DomainException`, `ErrorCode`), typed ids, `TicketsErrors` 0001–0010, `Ticket` built in four
  passes, 31 domain unit tests, the FsCheck property (make-it-fail-once confirmed: removing the auto-take in `Reply` is found
  in 2 tries), two architecture tests. 56 tests green. `TicketMessage`'s constructor made plain (no tuple assignment) in the
  build to match the lesson. Lessons 05–11 and the `y2-done` tag still open.
- **2026-11-20** — Lesson 05 (Database) written and followed in the scratch folder: PostgreSQL install section (Windows, macOS,
  Fedora, Ubuntu; **not run on this machine**, only the WSL Fedora server was used to run it), `TicketsDbContext`, `TicketsDatabase`,
  `IModuleDatabase`, `PostgresDatabase.EnsureExistsAsync`, `InitialCreate`, appsettings, the shared-app test collection and six
  database tests. 62 tests green; make-it-fail-once confirmed on the seed. Following found: the EF 10.0.4/10.0.14 version
  warning (fixed by pinning `Microsoft.EntityFrameworkCore.Relational`), the host needing the design package for `dotnet ef`,
  migrations being public classes (architecture-test exception), CA1848/CA1873. Lessons 06–11 and the `y2-done` tag still open.
- **2026-11-20** — Lesson 06 (Sign-in) written and followed in the scratch folder: Identity module (AppUser, `YasdaIdentityDbContext`
  with seeded roles and data-protection keys, dev users, `/auth/me`, `/auth/logout`, register blocked), `ICurrentUser`, cookie sign-in,
  `AuthorizeRouteView`, `Login`, `PasswordField`, signed-in test clients, `AuthTests`, and `Yasda.Web.UiTests` (7 Playwright tests, run
  in the real Edge against a live app on WSL PostgreSQL: all green). 73 + 7 browser tests. Following found: the home page answered 401
  until `App.razor` and `MapRazorComponents` were `AllowAnonymous`, and Identity's API has no logout (own endpoint). Lesson 05 fixes made
  on the way: migrations marked `generated_code`, CA1711 off for xUnit collections, `DatabaseTests` made module-aware. Lessons 07–11
  and the `y2-done` tag still open.
- **2026-11-20** — Lesson/build alignment pass for 03–06 (user: neither is the source of truth). Lessons changed to match the build: test
  helpers and names (`ClientFor`, `CreateUserAsync`, bearer tokens for API clients, `Wrong_password_is_401`, `Self_registration_is_disabled`,
  `Five_wrong_passwords_lock_the_account`, `Seeding_twice_changes_nothing`), `OpenDatabase` starting the app first (a real bug in the first
  draft of lesson 05). Build changed to match the lessons: `The_database_refuses_a_status_it_does_not_know`,
  `A_ticket_and_its_conversation_survive_a_round_trip`, `Each_development_user_has_the_role_their_address_says` added; `CurrentUser` and
  `GetCurrentUserEndpoint` written in plain form. Build DatabaseTests (8) and AuthTests (19) green on the Podman machine. Known, intended
  differences until later lessons: the lessons' `Configure(options, connectionString)` and per-module `IModuleDatabase` without a connection
  (the build's shared connection arrives with the first contract call in lesson 07), the throwaway `ping` feature, and the Testcontainers
  factory (lesson 12).
- **2026-11-20** — Bug sweep over lessons 01–06 and the build. Re-ran the build's suites after the alignment edits: Tickets unit 31,
  Identity unit 4, architecture 14, integration 98, all green. Lesson link/placeholder/style scan clean. Lesson 03's claims checked in
  a real browser (Ping answers "pong: hello", an empty message shows "The server answered 400."). Install commands checked against
  metadata: winget id `PostgreSQL.PostgreSQL.18` exists, Fedora's `postgresql-server` (18.x) provides `postgresql-setup`; macOS and
  Ubuntu commands are still unverified here. Lesson 06's Identity `.csproj` no longer lists packages twice. WRITING-STYLE now says
  throwaway lesson code (the `ping` tests) is exempt from "every test exists in the build".
- **2026-11-20** — Lesson 07 (File a ticket) written and followed in the scratch folder: `Identity.Contracts` + `UserDirectory`, the `CreateTicket`
  slice, `CommonErrors` + `ErrorCatalog`, `GlobalExceptionHandler`, `ErrorProblems`, catalog endpoints, OpenAPI + Scalar, `AddSharedInfrastructure`,
  `ApiClient`, `Notices`, `NoticeArea`, `PageHeader`, New ticket and Error codes pages, Ping removed. 87 tests + 10 browser tests (real Edge) green;
  make-it-fail-once confirmed for the unused code and the module reference (the reference test only fails once code *uses* a type from the other
  module). Build: six `TicketTests` and two browser tests added to match the lesson, build integration `TicketTests` (22) and `TicketUiTests` (6)
  green; the comment in `ErrorProblems` no longer mentions ₱. Not yet taught, still in the build: the UnsavedChanges guard on New ticket (lesson 11),
  the ticket page after filing (lesson 08/10). Lessons 08–11 and the `y2-done` tag still open.
- **2026-11-20** — Lesson 08 (Queues) written and followed in the scratch folder: Dapper, `IDbConnectionFactory` + `NpgsqlDataSource`, the SQL functions and
  `AddReadFunctions`, `SearchTickets` and `GetTicket`, `PagedResult`/`SearchText`/`ValidSort`, the queue and ticket pages, `ApiClient.Get`, sorting, and the
  CQRS architecture test. 106 tests + 13 browser tests green (real Edge); make-it-fail-once confirmed for the sort allow-list, the privacy rule and the
  CQRS rule. Build changed to match: plain-form handlers/endpoints/helpers, eight new integration tests, sorting and page-size rows, public-schema
  function check, a sorting browser test. Build integration 113, architecture 14, browser 22, all green. Lessons 09–11 and the `y2-done` tag still open.

---

# The ERP era (ended 2026-11-19)

The product was a Philippine ERP until 2026-11-19, when the user replaced it with YASDA, a service desk, to
leave every domain that needs BIR registration or permits. The code is the git tag `erp-final`. Below is the
ERP roadmap as it stood that day, unchanged except for heading levels.

The course used to end in a teaching build with deliberate shortcuts. It now ends in a working ERP a
business can run, and whose source can be sold. This file is the plan and the progress log. The rules live
in [CLAUDE.md](CLAUDE.md).

**Order of work:** code first, lessons second. Each milestone lands in the reference build
([course-validation/business/](course-validation/business/)) with the build and tests green, *then* the
lessons covering it are rewritten against that working code. Writing lessons ahead of code is how the old
course drifted.

---

### Decisions (2026-11-05)

| Decision | Choice | Replaces |
|---|---|---|
| Database | **PostgreSQL** (16+; dev on 18), snake_case, schema per module | SQL Server |
| Writes & transactions | **EF Core 10 (Npgsql)**, one DbContext per module, handlers use it directly (no repositories) | Dapper + insert/update stored procs, raw ADO.NET transactions |
| Reads | **Dapper + SQL functions** (`RETURNS TABLE`; PostgreSQL procedures can't return rows), shipped by EF migrations (`migrationBuilder.Sql`) | Stored procs applied by a custom `DatabaseInitializer` |
| Schema management | **EF Core migrations** (per-module history table); production via a migrations bundle | `001_schema.sql` scripts run on boot |
| Module boundaries | Everything `internal`; **one `.Contracts` project per module** is the only public surface | Contract in `Shared` (base) / `Contracts/` folder in module (Phase 15) |
| Reference builds | **One** build | `business` + `business-phase15` |
| Front end | **Blazor WebAssembly + MudBlazor**, hosted by `Erp.Api`; cookie auth for the browser; built along the course | None (Swagger only) |
| Deployment | **Compose on Podman** (2026-11-12; same files run on Docker), Caddy for HTTPS; IIS dropped 2026-11-06 (user decision); no API keys | IIS only, API keys |
| Tax | Regime (`Vat`/`PercentageTax`/`Exempt`), VAT rate, company details and BIR permit are **business data** in `invoicing.company_profile`, edited on a screen; special-discount programs in a Sales table; per-item VAT treatment and discount eligibility; each invoice stores its rate, breakdown, discount and seller; layout follows BIR RR 7-2024 Sec. 6(B) | 12% constant, `VatRegistered` flag; then (briefly) appsettings |
| Observability | **OpenTelemetry** logs/traces/metrics, health checks, OTLP export; local dashboard via .NET Aspire | None |
| Cross-module events | **Transactional outbox** + background dispatcher | Best-effort after-commit dispatch |
| Licensing | Permissive OSS only (MIT/Apache/BSD/PostgreSQL); FluentAssertions 8 → **AwesomeAssertions**; see [THIRD-PARTY-NOTICES.md](course-validation/business/THIRD-PARTY-NOTICES.md) | Mixed |
| Modules | Identity/Admin, **Sales, Inventory, Purchasing, Invoicing** | Sales + stock reservation only |
| Tutorial shortcuts | **Resolved** in the product (credit exposure, real stock movement, approval workflow, outbox, rate limiting/HTTPS) | Documented as ⚠️ limitations |
| Testing (2026-11-12, user decision) | **Every lesson from 02 on ends with tests**, edge cases included. New **Lesson 02 — Testing** teaches setup and use; each test kind is set up in the lesson that first needs it: architecture, property-based (FsCheck), integration, browser, race, coverage (coverlet), mutation (Stryker.NET), Testcontainers, CI (GitHub Actions). Key tests in full plus an edge-case table per lesson; every test exists in the reference build | Unit tests in lesson 03, everything else in lesson 12 |
| Containers (2026-11-12, user decision) | **Podman everywhere containers are used**, introduced in new **Lesson 12 — Containers and CI** after the reader has used a native PostgreSQL since lesson 05 (build up, then refactor). Deployment stays **Compose** files and an OCI `Dockerfile`, so the same files run on Docker | Docker only (deployment); native PostgreSQL for dev and tests throughout |

---

### Target solution layout

```
Erp.slnx
src/
  Erp.Api/                         host: Program.cs, auth, OpenTelemetry, health, hosts the Blazor app
  Erp.Web/                         Blazor WebAssembly + MudBlazor
  Shared/
    Erp.Shared.BuildingBlocks/     Entity, AggregateRoot, DomainException, contracts for ICurrentUser, IClock…
    Erp.Shared.Infrastructure/     EF/Dapper plumbing, outbox, security, telemetry (referenced only by Erp.Api)
  Modules/
    Identity/   Erp.Modules.Identity      (+ .Contracts once another module needs it)
    Sales/      Erp.Modules.Sales         + .Contracts
    Inventory/  Erp.Modules.Inventory     + .Contracts
    Purchasing/ Erp.Modules.Purchasing    + .Contracts
    Invoicing/  Erp.Modules.Invoicing     + .Contracts
tests/
  Erp.Modules.<X>.UnitTests/       domain tests, no database
  Erp.Integration.Tests/           whole API in memory against a fresh PostgreSQL erp_test database
  Erp.Architecture.Tests/          proves the boundary rules (no module→module reference, internal-only)
```

```mermaid
flowchart LR
  Api[Erp.Api] --> Sales & Inventory & Purchasing & Invoicing & Identity
  Sales[Sales] --> InvC[Inventory.Contracts] & InvoC[Invoicing.Contracts]
  Purchasing[Purchasing] --> InvC
  Invoicing[Invoicing] --> SalesC[Sales.Contracts]
  Inventory[Inventory] --> SalesC
```

A module only ever points at another module's **Contracts**; contracts point at nothing but BuildingBlocks,
so the graph can't form a cycle.

---

### Product scope

| Module | Features |
|---|---|
| **Identity / Admin** | Login (cookie + JWT), refresh tokens, change password, **user management** (create, roles, disable, reset password), audit of logins |
| **Sales** | Customers (CRUD, block/unblock, credit limit, terms), sales orders (create, edit, submit, **approval workflow**, cancel), credit exposure check, order search |
| **Inventory** | Items & categories (CRUD, pricing), warehouses, **stock receipts, adjustments (with reason), reservations, shipments** (`OnHand` really decreases), stock levels & movement history |
| **Purchasing** | Suppliers, purchase orders (create, approve, send), **goods receipt → Inventory**, partial receipts |
| **Invoicing** | Invoice from shipment, payments, customer balance & aging (feeds Sales' credit check), invoice PDF (PdfSharp/MigraDoc) |

🚫 **Out of scope:** general ledger / full accounting, payroll, HR, multi-currency, multi-company, POS.

⚠️ **BIR compliance (Philippines).** Software that issues invoices may need BIR registration (CAS/CBA) and
e-invoicing (EIS) support. The Invoicing module will be built to sound practice (sequential, gap-free
numbering, no deletes, void-with-reason), but **what BIR requires must be confirmed with a tax adviser
before selling.**

---

### Milestones

Status: ⬜ not started · 🟨 in progress · ✅ done

Finished milestones keep one line here. Their full checklists, and the dated log, are in
[ROADMAP-HISTORY.md](ROADMAP-HISTORY.md).

- M0 — Rules & plan ✅
- M1 — Foundation swap (existing features, new plumbing) ✅ code · ✅ lessons
- M2 — Production bar on existing scope ✅ code · ✅ lessons
- M3 — Complete Sales, Inventory, Identity ✅ code · ✅ lessons (14–17)
- M4 — Blazor front end ✅ code · ✅ lessons (built along the way, from lesson 01)
- M5 — Purchasing ✅ code · ✅ lesson 18
- M6 — Invoicing ✅ code · ✅ lessons 19–21 (BIR registration is the business's step)
- M7 — Packaging & install ✅ code · ✅ lessons (22–24) · ⚠️ Docker not run here
- M8 — Tests in every lesson, and Podman ✅ code · ✅ lessons (decided and done 2026-11-12/13) · ⚠️ `podman compose up` not run
- L — Lessons ✅ (all milestones)
- M9 — Best-practices alignment ✅ (decided 2026-11-13, done 2026-11-14)

Left open on purpose inside those milestones:

- [ ] Warehouses: out of scope for this release (one warehouse); listed in lesson 24
- [ ] Two-factor sign-in: not built; listed in lesson 24
- [ ] ⚠️ BIR registration (CAS) and a tax adviser's review of the printed invoice: the business's step (lesson 24)
- [ ] The seniors' 5% basic-necessities discount (weekly cap, purchase booklet): not built; listed in lesson 24

#### M10 — Sellable: approvals, sorting, and the gaps a buyer sees 🟨 (decided 2026-11-15)

User decisions (2026-11-15): close the gaps lesson 25 listed as "not built" that would stop a sale; make the
approval limit data, with a per-customer override; credit holds go to accounting, not sales; an "Awaiting my
approval" page; every paged list sorts on the server. **Build first, lessons after**: each item lands as code and
tests, and its lesson is written in a second pass once the design has settled (an explicit exception to the
same-edit rule, so later features don't force rewrites of lessons written days earlier).

Approvals and sorting (code ✅ · lessons ⬜):

- [x] Sales: `sales_settings.approval_threshold` (seeded ₱50,000, Admin edits it) + `customer.approval_threshold`
      (null = company's; ₱0 = every order). `ApprovalPolicy` constant removed
- [x] Over the credit limit is a **credit hold**, not a refusal: the order waits (`PendingApprovals` flags:
      `Manager`, `CreditRelease`); `ApprovalNeedsRules`: SalesManager approves size, Accountant releases credit,
      Admin both; creator never; reject by anyone whose approval is awaited. SALES-0003 now means "on credit hold";
      SALES-0030 "not your approval". Drafts may go over credit (the check moved entirely to Submit)
- [x] Purchasing: `Draft → submit → PendingApproval → approve | send back (to Draft, with reason)`;
      `purchasing_settings.approval_threshold` (seeded ₱0 = an admin approves every PO, as before); PURCHASING-0015
- [x] "Awaiting my approval" page (`awaitingMe=true` on both searches; a role sees only what it may approve, never
      its own); Approval rules page (Admin); customer dialog edits the override; order/PO pages show what an order
      waits for and who released credit
- [x] Server sorting: `ValidSort` allow-list per query, `p_sort`/`p_desc` in the SQL functions (one `CASE` per
      column and direction; nothing built from text); `GridSort` + `ListAddress` keep the sort in the address
      (`sort=`, `desc=true`) and restore the arrow (`InitialDirection`). Done: sales orders, customers, price list,
      purchase orders, suppliers, users; client-side on aging and 2307. Items, shipments and invoices get theirs
      with costing, partial shipments and credit memos (their functions change then anyway). Logs (movements,
      sign-in) stay in time order on purpose
- [x] Squashed (user decision, 2026-11-15): no `.v2` files or extra migrations in the build. Each changed function
      was folded into its `.v1.sql`, and every module's migrations regenerated as one `InitialCreate` + one
      `AddReadFunctions` (lesson 05's convention). A dev database created before this must be recreated. The lessons
      will show the steps as `.v2` files and named migrations, the way lessons 15 and 18 already do
- [x] `MoneyColumn` is now `MoneyColumn.Of<T>(title, property, …)`, which writes the `PropertyColumn` in place.
      Fixes a bug that predates M10: a column inside a wrapper component joins the grid after its siblings, so every
      amount column rendered last (after the ⋮ menu)
- [x] Tests: approval rules (unit), PO workflow (unit), credit hold, customer limit, admin-only limit, awaiting-me
      filter, sorting allow-list and order (integration), approvals queue and sort-in-address (browser)
- [x] MUDBLAZOR.md: `MoneyColumn.Of`, sortable columns (it now runs ahead of lesson 08, which still shows the
      old `<MoneyColumn>` tag and unsorted lists)
- [ ] Lessons: 04 (rules), 09–10 (submit/approve), 15 (customer limit), 18 (PO workflow), 08 (sorting)

The buyer gaps, in build order (code ⬜ · lessons ⬜):

- [x] Inventory costing (code ✅ · lesson ⬜): `UnitCost` (4 decimals, never negative) and a moving average on
      `item.average_cost`; a receipt locks the item row (`FOR UPDATE`) and re-averages; shipments and stock lost leave
      at the average, stock found at a stated cost or the average; every movement and shipment line stores its unit
      cost; Purchasing passes the PO line's cost (`IStockReceiving` gained `unitCost`). Cost is shown to clerks,
      buyers, accountants, sales managers and admins, never to reps (nulled in the handler, cost sorts ignored).
      Items page: average cost, value, total stock value (`/api/stock-valuation`); movements show cost and value;
      PO lines prefill with the average
- [x] Partial shipments (code ✅ · lesson ⬜): order lines track `shipped_quantity`; `PartiallyShipped` and
      `Closed` statuses; `RecordShipment` refuses a line not on the order or over what's left (SALES-0031); an order
      with an SC/PWD discount ships whole (SALES-0032) so its one invoice equals the order; close short releases the
      reservation and takes the unshipped value off the balance; `ShipmentRecorded` carries lines with cost, and each
      shipment gets its own invoice billing what shipped, with item and unit cost on each line (margins). Ship
      dialog lets the clerk lower quantities. Shipments list sorts and shows cost of goods
- [x] CSV import (code ✅ · lesson ⬜): Import data page (Admin; accountants see opening balances). The browser
      reads the CSV (`Csv`, RFC 4180) and sends typed rows; each module checks every row with its domain and answers
      per-row errors with codes (`ImportResult`); Commit saves all or nothing. Customers (SALES-0033 already exists),
      items with opening stock at cost (an "Opening stock" adjustment), prices by SKU and category name (SALES-0034
      duplicate row), and opening balances: an `Invoice` flagged `IsOpeningBalance` with its own `OB-` series (never
      the BIR series), no tax breakdown, never printed or reissued; it appears in aging and takes payments, and Sales
      adds it to the customer's balance (`OpeningBalanceCharged`/`Voided`, idempotent by document number in
      `applied_charge`). New contract `ICustomerDirectory`. Invoices list sorts. MudFileUpload in MudBlazor 9 uses
      `CustomContent` (`ActivatorContent` is gone and was silently ignored)
- [x] Returns and credit memos (code ✅ · lesson ⬜): `CreditMemo` aggregate, own `CM-` series; `Invoice.Credit` credits
      chosen lines and quantities (earlier memos count; INVOICING-0031…0039), with the VAT of what's credited at the
      invoice's own rate; an SC/PWD invoice is credited whole and the memo mirrors it. What's still owed is reduced first
      (`invoice.credited`, status `Credited` when nothing was paid), the rest is a refund due, recorded once paid out.
      Returned goods come back in the same transaction at the cost they left with (`IStockReturns`, movement kind
      `Return`); Sales takes the applied part off the balance (`CreditMemoIssued`, idempotent in `applied_credit`).
      Aging subtracts credits. Credit memo PDF (counted, REPRINT). Invoice page: Credit memo dialog, memos with print
      and Record refund; Credit memos list (sortable, refunds to pay). No void of a credit memo yet: a wrong one is
      corrected by invoicing again
- [ ] Accounts payable: supplier bills, PO ↔ receipt ↔ bill match, payments, Form 2307 issued
- [ ] Reorder points, low-stock list, stock count with variance posting
- [ ] Reports + CSV export: sales by customer/item/rep/period, stock valuation, BIR summary lists
- [ ] Change audit on master data (who changed a credit limit, price or customer, and when)

---

### Risks to retire early

Retired risks are in [ROADMAP-HISTORY.md](ROADMAP-HISTORY.md).

- **Course length.** Done: 24 lessons, about 55–65 hours. Later lessons show new ideas in full and point to
  the reference build for screens built from patterns already taught.
- **Full `podman compose up` not executed yet.** Images build with Podman and db + migrate + app ran together in
  Production; run lesson 24 end to end (with Caddy and backups) on a Linux server before the first sale.
- **`podman exec` broken by crun 1.31 (found 2026-11-15).** Fedora updated crun 1.30.1 → 1.31 on 2026-11-15; from then
  every `podman exec` into a container whose OOM score is not above the caller's fails with `crun: write to
  /proc/self/oom_score_adj: Permission denied`. Testcontainers' PostgreSQL readiness check and `create-roles.sql` both
  use exec, so the integration tests hang. Not the kernel: the suite passed on 2026-11-13 under kernel 7.3.3 with crun
  1.30.1. Fix on the machine, not in the code: `sudo dnf downgrade crun` (or install crun-1.30.1-2.fc45 from Koji),
  then `sudo dnf versionlock add crun` until a fixed crun ships. No reboot needed. Docker in CI is unaffected.
- **Selling source vs. a public course.** If the course is published openly and ends in the full product,
  the product's source is effectively free. Decide how the course is distributed before M4.

---

### Log

One dated line per landed change goes in [ROADMAP-HISTORY.md](ROADMAP-HISTORY.md), at the end of its log.
- **2026-11-20** — Lesson 09 (Take a ticket) written: the `xmin` row version (and the `AddTicketRowVersion` migration, which Npgsql turns into no SQL), `FindStaffAsync`, `TICKETS-0011`, `TakeTicket`, `AssignTicket`, the "Take it" button, `ApiClient.Post`, and the race tests. Build changed to match: Take/Assign endpoints and handler rewritten in plain form, take/assign tests moved into `TakeTicketTests` (11 cases, adding the deterministic stale-copy test and the 404/403/400 doors), a browser test for Take. Build integration 121, browser 23, all green; make-it-fail-once confirmed for both race tests (3 of 3 runs). The "Assign to" screen is left for lesson 16 (needs `api/staff`). Debts for later lessons: lesson 10 introduces `GetVisibleTicketAsync` (lesson 09 loads by id) and folds `Create`/`Post` into the build's `Change`/`Send` helpers; lesson 16 swaps `FindStaffAsync`'s inline SQL (three role parameters, no disabled check) for `identity.list_staff` and adds the disabled check. Not run in a scratch folder: the lesson was checked against the reference build only. Lessons 10–11 and the `y2-done` tag still open.
- **2026-11-20** — Lesson 10 (The ticket's life) written: `GetVisibleTicketAsync` (Take/Assign now use it), `ChangeTicketStatus` (one handler, five endpoints), `ApiClient` tidied into `Change`/`Post`/`Create`/`Fail<T>` (no `Put`/`Delete` yet: lesson 11 and 16 add them), the ticket page's step buttons and inline cancel. Build changed to match: endpoints in plain form, lifecycle tests moved into `TicketLifeTests` (12 cases; the old lifecycle test stays in `TicketTests` for lesson 11, since it uses replies), a browser test for the working-to-reopened flow. Build integration 129, browser 24, all green; make-it-fail-once confirmed for the role door and the visibility check. Not run in a scratch folder (checked against the reference build only). Auto-closing a resolved ticket stays with the Y5 settings (E4). Lessons 11 and the `y2-done` tag still open.
- **2026-11-20** — Lesson 11 (Replies and notes) written: `ReplyToTicket`, `ChangePriority`, `ApiClient.Put` (via a private `Send`), the reply box with the internal-note checkbox, the priority list, `.check` CSS, `TicketDetail.IsFinished`. Build changed to match: both endpoints, the ticket page's helpers and `ApiClient` rewritten in plain form; reply, note, priority and stale-copy tests moved out of `TicketTests` into `ConversationTests` with 6 new tests (7 cases). **Removed a dead `TicketsDbContext.SaveChangesAsync` override** ("touch the ticket on a new message"): `Ticket.Reply` already sets `UpdatedUtc`, so the ticket row is always part of the save; proved by running the conversation tests without the override (all green). The stale-copy test now uses an internal note, so it fails if `UpdatedUtc = nowUtc;` is deleted from `Reply` (checked), and `Internal_notes_are_hidden_from_the_requester` fails if `get_ticket_messages` is always told "staff" (checked). Also fixed lesson 09's undefined `StatusSaying` helper. "Edits" in the mapping means the priority change: the build has no subject or message edit, by design. Build: unit 31, architecture 14, integration 136, browser 24, all green (integration run on crun 1.29.1; crun 1.31 hangs `podman exec`). **Lessons 09, 10 and 11 were checked against the reference build only, not followed in a scratch folder.** The `y2-done` tag is still open.
- **2026-11-20** — Lessons 01–11 followed end to end in a scratch folder from nothing (`~/Projects/dotnet/yasda-scratch/yasda`, one commit per lesson), by a script that writes each lesson's complete-file code blocks in order, with every edit, command, make-it-fail-once step and run check done by hand. Every test count the lessons state matched (23, 56, 62, 74+7, 87+10, 106+13) and every make-it-fail-once failure matched its description. Deviations of the machine, not of the lessons: PostgreSQL ran as a private cluster as the user on port 5432 (no `sudo` for the service), and the browser tests ran on Playwright's Chromium (`YASDA_UI_BROWSER=chromium`) because there is no Chrome. **Lesson bugs found and fixed:** 02 (adding `ReferenceOutputAssembly="false"` breaks the build instead of a test; the fail-once step is now `MapStaticAssets`), 04 (the first example test was cut off and wouldn't compile), 05 (the test factory already held lesson 06's sign-in code and referenced Identity; the "no second seeding" line was wrong), 06 (no way to get a browser on a machine without Chrome or Edge), 08 (the SQL blocks had no file paths and `count_tickets` appeared twice), 09 (`StatusSaying` undefined; `ef migrations remove` needs `--force`), 10 (a duplicate `TicketDetail` step), 11 (field-line count and where the reply form goes). Lessons 09, 10 and 11 had only been checked against the reference build until now. Not run: lesson 06's change-the-wrong-password-sentence step, and the install sections (the tools were already here). The `y2-done` tag is not made.
- **2026-11-20** — Verification pass over everything the scratch run had skipped. **Verified:** lesson 01's "Restore failed" (NU1008, in the lesson's own order); lesson 02's one-test checkpoint (total 1, failure at `HostTests.cs:15`); lesson 03's four unit tests and its Ping page in a browser (`pong: hello`, then "The server answered 400."); lesson 04's four `Ticket.cs` passes (each compiles with 0 warnings), its 35 and its 8-or-29 counts; lesson 05's "all 56 still pass" mid-lesson; lesson 06's wrong-password step (that test goes red and a trace zip is written); lesson 07's `psql` row and its remove-`required` error with the link to `YASDA-0001`; lesson 08's sort, Back, filter and trail walkthrough in a browser; lesson 11's closed ticket (no reply box, no priority list). **Install sections:** Fedora's whole PostgreSQL flow (initdb, the `ident` default, the "Ident authentication failed" message, the fix) and Ubuntu's `apt` flow ran in clean containers; every winget id, Homebrew cask and formula, Snap and VS Code extension id was looked up in its registry. **Fixed:** lesson 01 macOS (`dotnet-sdk` is now .NET 11; the lesson says `dotnet-sdk@10`), lesson 01 Ubuntu (24.04 has .NET 10 in its own archive; the PPA is for 22.04), lesson 04 (the FsCheck failure text, and the test counts now say what a reader who wrote only the shown tests gets). **Could not run:** the Windows and macOS installs themselves (the package names exist, nothing more is known), and Ubuntu's "starts the server by itself" (a container has no systemd).
- **2026-11-20** — Y3 Part A (A1–A9) built, build only (no lesson yet): the Sla module (`SlaClock`, `SlaPolicy`, seeded policies per D3, `GET`/`PUT /api/sla/policies`, `/sla-policies`), `Tickets.Contracts` and `Sla.Contracts`, six Tickets domain events published as integration events, ticket ids from a sequence, Tickets' `ticket_sla` copy with `LEFT JOIN` in `search_tickets` and `get_ticket` and the `nextDue` sort, SLA fields hidden from requesters, the queue's SLA column with row markers, the ticket header's SLA fact, `Format.Sla`, `Yasda.Web.UnitTests`, `Yasda.Modules.Sla.UnitTests` (with `FakeTimeProvider`, MIT, in the notices), and the outbox tests parked since Y1. Dockerfile and `migrate.sh` list Sla. Found and fixed a microsecond-truncation bug that made an on-time reply count as late. Whole solution 303 passed, 27 browser tests skipped; browser suite 27 of 27 against a live app. Deviations and the open question are listed under Part A in ROADMAP.md.
- **2026-11-20** — Y3 Part B (B1–B4) built, build only (no lesson yet): Identity `Team` with members and notify modes, `ITeamDirectory`, `TeamRenamed`; Tickets `Category`, ticket category and team, `RouteTicket`, team filter and "No team yet", `NotInTeam` guards on take, assign and reply, rename copies; pages `/teams`, `/categories`, routing on the ticket page. Identity and Tickets migrations regenerated. Whole solution 417 passed, 34 browser tests skipped; browser suite 34 of 34; migrate image verified twice on an empty database. Deviations are listed under Part B in ROADMAP.md.
- **2026-11-21** — Y3 Part C (C1–C3) built, build only (no lesson yet): Identity `outgoing_mail`, `IMailQueue`, `IMailer`/`SmtpMailer` and the `MailSender` background service (`yasda.mail.sent`/`failed`); Tickets `TicketAssignedEvent`, `ReplyAddedEvent`, `TicketCreatedEvent` with `EventId`/`Subject`/`TeamId`, and `EmailOnNewTicket`, `EmailOnAssignment`, `EmailOnReply`; `App:PublicUrl`. Identity migrations regenerated. Whole solution 435 passed, 34 browser tests skipped. Deviations are listed under Part C in ROADMAP.md.
- **2026-11-21** — Lesson 12 (containers and CI) written and followed in the scratch folder: Podman, the dev database in a container, Testcontainers in the factory, coverage and mutation testing, the GitHub workflow. Build changes: dev login `yasda_dev` (appsettings + README), a Tickets `stryker-config.json`, `ci.yml` mutates Tickets then Identity. Lesson 02's coverage pointer fixed (11 → 12), lesson 11 and START-HERE link to 12.
- **2026-11-21** — Outbox observability built for lesson 14: `outbox_message.trace_parent` (delivery joins the request's trace), `yasda.outbox.pending`/`parked` gauges, `OutboxHealthCheck` (Degraded), `OutboxBacklog`/`OutboxTable`; Identity, Tickets and Sla migrations regenerated. Whole solution 438 passed, 34 browser skipped.
- **2026-11-21** — Lessons 13–19 written overnight (user asleep): 13 events and the outbox, 14 Sla answers, 15 observability, 16 users and the sign-in log, 17 teams, 18 categories and routing, 19 email, each with ANSWER-KEY and GLOSSARY entries; lesson 13 of the plan was split in two and the later Y3 lessons regrouped (28 lessons now). Whole solution 438 passed, 34 browser skipped; the reader's project passed its own suites at every lesson (integration 101/123/131/145/168/194/206, browser 19–32).

- **2026-11-21** — Y4 built (K0–K8): the Knowledge module (`Article` with a working copy, numbered versions, an edit list and a self-written history; the review Draft → In review → Published with the four-eyes rule and the Admin exception; archive and restore), `ITeamDirectory.LeadsTeamOfAsync` and `identity.leads_team_of.v1.sql`, the staff and reader endpoints, view counts and the popular list, and the screens (`/kb`, `/kb/{id}`, `/kb/manage`, `/kb/manage/{id}`, a search box and popular list on Home). Green: 200 unit, 14 architecture, 268 integration, 41 browser tests. Make-it-fail-once done for five rules. `GET /api/staff` admits KbEditor; the dev database must be dropped and recreated.
- **2026-11-21** — Lessons 20 and 21 written and verified in the scratch reader project (`46da7bd`, `194defd`; 229 and 244 integration tests green; lesson 21 also its 7 browser tests; every edit snippet checked against the code). One lesson 20 came out at 184 KB, so, as agreed in F8, the user chose to split it: 20 is the writing side behind the API, 21 the reading side and every screen. Every lesson from 22 on moved up by one (29 lessons now).
- **2026-11-21** — Full compose install run on Fedora (rootless Podman); two compose.yaml bugs fixed (short image names, SELinux on the certificate secret).
- **2026-11-21** — Y5 build, steps S0–S7: `BusinessCalendar` (FsCheck, two zones), the editable calendar and `CompanyZone`, Philippine holidays 2026-2027 from the proclamations, deadlines in open hours with recompute on edit, pause and resume, the breach scheduler, review mail, automatic rules. 284 unit, 14 architecture, 295 integration, 48 browser tests green. Lessons 22-26 and S3b not started.
- **2026-11-21** — Y5 lessons 22-27 written (business time, holidays and the screen, deadlines in open hours and the pause, the breach scheduler and review mail, automatic rules, category SLAs), built in the scratch project (all suites green there) and checked against it; later lessons renumbered to 28-33. Y5 done; Y6 and Y7 next.
- 2026-11-29: The screens got a left side column (lesson 01 CSS), a phone-friendly ticket list (`wide-only` columns, lesson 21), a Settings page that gathers every setting with its current value (lesson 31), and three themes: reader (default), light and dark, chosen on Settings, with a contrast test over all three (lesson 31). An article's body is now written in Quill and stored as HTML that `ArticleHtml.Clean` (HtmlSanitizer) cleans on every save; search needed no change (lesson 30, section 7).
