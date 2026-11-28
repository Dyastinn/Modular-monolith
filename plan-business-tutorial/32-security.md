# Lesson 32 — Security and Privacy: Closing the Doors We Left Open

Good day, developer! So far we have built YASDA the way you build a house you are going to live in: for the people who are meant to walk in. Today we walk around it the way somebody who wants to break in would. Is there a door that is not locked? Is there a window a stranger can climb through? What happens if they try a thousand passwords? What if somebody steals a backup? And one more thing, a quieter one: what do we owe the people whose tickets we keep? By the end, YASDA locks every endpoint, talks only over HTTPS, tells browsers what a page may and may not do, slows down password guessing, encrypts the keys that sign you in, proves *every* endpoint against *every* role with one test, and deletes old tickets, files and all, when an Admin says it is time. It takes about four hours. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **Security headers** | Five headers on every answer, and a different Content-Security-Policy for the API and for the pages |
| **HTTPS and HSTS** | Plain HTTP is sent to HTTPS, and browsers are told to insist on it for a year |
| **CORS, closed** | No other website may call our API from a browser |
| **Rate limiting** | A budget of requests per minute for everyone, and a strict one for sign-in |
| **Encrypted sign-in keys** | The keys that sign cookies are encrypted with a certificate, so a stolen copy of the database cannot forge a sign-in |
| **Short sessions** | Bearer and refresh tokens that expire in minutes and days, and a cookie that expires in hours, all set in configuration |
| **Retention** | An Admin's rule that deletes closed and cancelled tickets, with their files and SLA clocks, after N days |
| **The security matrix** | One test that tries every `/api` endpoint with every role and with nobody signed in |

## Why we build it this way

### The pain: it works, and that is the problem

Everything we built works for the people we imagined. Security is about the people we did not. Six of them, and each one needs a different answer:

- **The curious stranger** who guesses an address: `/api/users`, `/api/reports/times`. If one endpoint forgot its `RequireAuthorization`, nothing says so. A missing lock does not make a noise.
- **The password guesser** who tries ten thousand passwords against `agent@yasda.local`. Lockout (lesson 06) protects one account at a time. Nothing yet stops a guesser from trying a thousand accounts.
- **The hostile page.** A requester's ticket subject, or an article body, contains `<script>`. Or another website embeds our app in a frame and tricks someone into clicking.
- **The person on the cafe's Wi-Fi.** On plain HTTP, they read every cookie that goes by.
- **The thief with a backup.** Our sign-in keys sit in a database table. A copy of that table lets them forge a cookie for the Admin. Backups are copied, and copies get lost.
- **Time.** A closed ticket from five years ago holds a stranger's name, their problem, perhaps a screenshot of their screen. Nobody needs it, and every year we keep it, we are responsible for it.

### The fix, in layers

No single thing protects an application. Each layer assumes the one before it failed:

- **Headers** tell the browser what it may do with what we send: no guessing at types, no framing, no scripts from elsewhere.
- **HTTPS** and **HSTS** make the wire private, and make the browser refuse to go back to plain HTTP.
- **Rate limits** make guessing too slow to be worth it.
- **An encrypted key store** means a copy of the database alone is not enough.
- **A test of every endpoint against every role** turns "I think nothing is open" into a fact that is checked on every build, including for endpoints nobody has written yet.
- **Retention** means that data we do not need is not there to be stolen.

### Now, let's be honest about the cost here

- **A Content-Security-Policy is strict, and strict breaks things.** No inline scripts and no inline styles means every script and style lives in a file. We decided that in lesson 01, which is why the app has no `style=`. A policy you cannot satisfy is a policy you turn off, so we keep ours satisfiable.
- **Rate limits can hit honest people.** A busy office behind one address shares one budget. The numbers are settings so an installation can raise them, and the browser tests raise them (lesson 06's trap).
- **A certificate is one more thing to look after.** If it is lost, the keys it protects can no longer be read, and every signed-in person has to sign in again. That is bearable. It is also the only price.
- **Retention is permanent.** A deleted ticket is gone, with its numbers in the reports. That is the point, and it is why the setting is off until an Admin turns it on, and why the screen says so.
- **The matrix tests refusals, not success.** It proves nobody *unauthorized* gets in. The other tests prove the authorized do.

## 1. Headers: what the browser may do with our answers

One middleware sets them all, on every response. Here it is whole:

```csharp
// src/Yasda.Api/Security/SecurityHeadersMiddleware.cs (new)
namespace Yasda.Api.Security;

internal sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext ctx)
    {
        var headers = ctx.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

        // JSON never needs scripts, styles or frames. The Blazor app needs its own files and WebAssembly (which
        // browsers class as eval); nothing from any other site, and no inline styles. The API browser
        // (/scalar) is development-only and brings its own scripts.
        if (ctx.Request.Path.StartsWithSegments("/api"))
            headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
        else if (!ctx.Request.Path.StartsWithSegments("/scalar"))
            headers.ContentSecurityPolicy =
                "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; " +
                "img-src 'self'; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; " +
                "form-action 'self'; frame-ancestors 'none'";

        return next(ctx);
    }
}
```

What each header says to the browser:

| Header | What it says |
|---|---|
| `X-Content-Type-Options: nosniff` | "Believe the `Content-Type` I sent. Do not guess a different one from the bytes." Without it, a browser might decide a file we sent as text is really a script, and run it. This is the header lesson 28 promised for downloads |
| `X-Frame-Options: DENY` | "Never show this inside a frame." Stops another site framing our app and tricking someone into clicking a button they cannot see (**clickjacking**) |
| `Referrer-Policy: no-referrer` | "Do not tell the next site where the person came from." A ticket's address has its number in it |
| `Permissions-Policy` | "This site never needs the camera, microphone or location." If a script did get in, it could not ask |
| `Content-Security-Policy` | The big one, below |

### The Content-Security-Policy

A **Content-Security-Policy (CSP)** is a list of rules the browser enforces about what a page may load and run. It is the last defence against cross-site scripting: even if an attacker gets `<script>` into a page, the browser refuses to run it, because the page's policy says scripts come only from our own files.

We send two policies, because two kinds of answer pass through:

- **The API's answers** are JSON. `default-src 'none'` says "load nothing at all", and `frame-ancestors 'none'` says "never in a frame". JSON needs no scripts, no styles, no images.
- **The pages and their files** are the Blazor app. `default-src 'self'` says "only from my own address" for everything not mentioned. `script-src 'self' 'wasm-unsafe-eval'` allows our scripts and WebAssembly. Browsers class running WebAssembly as `eval`, and `'wasm-unsafe-eval'` allows *that* without allowing `eval` of text, which is what attackers use. `style-src 'self'` means no inline `style=`, which is why DESIGN.md forbids it. `form-action 'self'` means forms post only to us. `object-src 'none'` forbids plug-ins. `base-uri 'self'` stops an injected `<base>` tag from redirecting every relative link.

There is one exception, `/scalar`, the API browser you use in development. It brings its own scripts and is switched off in production.

Wire it into `Program.cs`. We add the namespace at the top, and one line after the status-code pages:

```csharp
// src/Yasda.Api/Program.cs (added, in the usings)
using Yasda.Api.Security;
```

```csharp
// src/Yasda.Api/Program.cs (added, after the UseWhen that serves the app's not-found page)
app.UseMiddleware<SecurityHeadersMiddleware>();
```

## 2. HTTPS, and a browser that will not go back

**HTTPS** is HTTP inside TLS, an encrypted tunnel. Two lines make us use it, and one makes browsers remember:

```csharp
// src/Yasda.Api/Program.cs (added, before the security headers line)
if (!app.Environment.IsDevelopment())
    app.UseHsts();
app.UseHttpsRedirection();
```

```csharp
// src/Yasda.Api/Program.cs (added, with the other builder.Services lines)
builder.Services.AddHsts(o =>
{
    o.MaxAge = TimeSpan.FromDays(365);
    o.IncludeSubDomains = true;
});
```

- **`UseHttpsRedirection`** answers a plain-HTTP request with a redirect to the HTTPS address.
- **`UseHsts`** adds `Strict-Transport-Security: max-age=31536000; includeSubDomains` to every HTTPS answer. **HSTS** is a promise the browser keeps for a year: "this site is HTTPS only; never even try HTTP". It closes the one gap redirection leaves: the very first request, on plain HTTP, before the redirect.
- **Never for `localhost`.** ASP.NET Core's HSTS middleware skips `localhost`, `127.0.0.1` and `[::1]` on purpose, so even a Production run on your own machine does not send the header. To see it, reach the server by a real host name.
- **Not in development.** A browser that has seen HSTS for `localhost` refuses plain HTTP on `localhost` for a year, for every project you ever run there. That is a headache you do not want, so development is left out on purpose.

Hosts behind a **reverse proxy** need one more thing. Lesson 33 puts Caddy in front of the app: Caddy speaks HTTPS to the world and plain HTTP to us, so without help the app would think every request is insecure and redirect forever. The setting `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` makes ASP.NET Core believe the proxy's `X-Forwarded-Proto` header. We set it there, where the proxy is, and nowhere else: trusting that header from the open internet would let anyone claim to be the proxy.

We also stop the server naming itself. Kestrel sends `Server: Kestrel` on every answer, which tells an attacker what to look up. One line:

```csharp
// src/Yasda.Api/Program.cs (added, right after the builder is created)
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
```

## 3. CORS, closed

Lesson 28 said a page on another site cannot call our API from a browser, because the browser first asks the API's permission and the API gives none. That asking is **CORS** (Cross-Origin Resource Sharing). By default a browser lets a page call only its own site. A server can *open* it to other origins by answering that preflight with permission. We never open it. We do configure it, though, so the decision is explicit and an installation that really needs another origin can say so:

```csharp
// src/Yasda.Api/Program.cs (added, with the other builder.Services lines)
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (builder.Configuration.GetValue<bool>("Cors:AllowAnyOrigin"))   // development only
        p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    else
        p.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod();
}));
```

```csharp
// src/Yasda.Api/Program.cs (added, right after UseRouting)
app.UseCors();
```

```json
// src/Yasda.Api/appsettings.json (added)
  "Cors": {
    "AllowAnyOrigin": false,
    "AllowedOrigins": []
  },
```

An empty list of origins means no origin is allowed. `AllowAnyOrigin` exists for a developer who runs the browser app from a different port; no installation should switch it on.

## 4. Rate limiting

A **rate limit** is a budget: so many requests per minute, then "429 Too Many Requests". We keep two budgets. Everyone who calls the API gets a generous one (300 a minute, enough for a busy agent). The sign-in endpoints get a strict one (10 a minute per address), because that is where guessing happens. Here is the whole file:

```csharp
// src/Yasda.Api/Security/RateLimiting.cs (new)
using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Api.Security;

internal static class RateLimiting
{
    public static IServiceCollection AddYasdaRateLimiting(this IServiceCollection services, IConfiguration config)
    {
        var limits = config.GetSection("RateLimiting");
        var perClient = limits.GetValue("RequestsPerMinute", 300);
        var auth = limits.GetValue("AuthRequestsPerMinute", 10);

        return services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (ctx, _) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    ctx.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };

            // Only the API is budgeted. The app's own files (dozens on first load) and health checks are not.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                ctx.Request.Path.StartsWithSegments("/api")
                    ? RateLimitPartition.GetFixedWindowLimiter(ClientKey(ctx), _ => PerMinute(perClient))
                    : RateLimitPartition.GetNoLimiter("not-api"));

            // Sign-in endpoints: per IP and strict, to slow password guessing (lockout covers a single account).
            o.AddPolicy(RateLimitPolicies.Auth, ctx =>
                RateLimitPartition.GetFixedWindowLimiter($"ip:{ctx.Connection.RemoteIpAddress}", _ => PerMinute(auth)));
        });
    }

    private static string ClientKey(HttpContext ctx)
    {
        var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is not null) return $"user:{userId}";
        return $"ip:{ctx.Connection.RemoteIpAddress}";
    }

    private static FixedWindowRateLimiterOptions PerMinute(int permits) =>
        new() { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 };
}
```

Let's read it in three parts.

- **The global limiter** is a `PartitionedRateLimiter`. A **partition** is a separate budget for a separate key. `ClientKey` is the signed-in person's id, or the caller's IP address if nobody is signed in. So one noisy agent cannot use up everyone else's budget, and a person on two devices shares one budget. Only paths under `/api` are budgeted: the app's own files (dozens on a first load) and the health checks are not.
- **The `Auth` policy** is a second, stricter, per-IP budget that we attach by name to the sign-in endpoints. We cannot partition by user there, because nobody is signed in yet, and the guesser does not tell us which account they will try next.
- **`OnRejected`** adds the `Retry-After` header, so a well-behaved client knows how many seconds to wait.

`QueueLimit = 0` means a request over the budget is refused at once, not parked in a queue. A queue would give an attacker a way to hold our memory.

The policy's name is a constant in BuildingBlocks so both projects agree on it:

```csharp
// src/Shared/Yasda.Shared.BuildingBlocks/Abstractions/RateLimitPolicies.cs (new)
namespace Yasda.Shared.BuildingBlocks;

public static class RateLimitPolicies
{
    public const string Auth = "auth";
}
```

Now attach it to the sign-in endpoints, in `IdentityModule`. The identity API's group gets one more line at the end of the chain you wrote in lesson 06:

```csharp
// src/Modules/Identity/Yasda.Modules.Identity/IdentityModule.cs (changed, in MapIdentityModule)
// Before:
//             .AddEndpointFilter(async (context, next) => { ... });
// After: the same filter, then
            .RequireRateLimiting(RateLimitPolicies.Auth);
```

And register the limiter, read its two numbers from configuration, and put it in the pipeline:

```csharp
// src/Yasda.Api/Program.cs (added)
builder.Services.AddYasdaRateLimiting(builder.Configuration);
// ...
app.UseRateLimiter();   // after authentication, so limits are per user where possible
```

The order matters: `UseRateLimiter` must come *after* `UseAuthentication` so `ctx.User` is known when `ClientKey` asks for it, and before `UseAuthorization`. The pipeline now reads, in order: routing, CORS, authentication, rate limiter, authorization.

```json
// src/Yasda.Api/appsettings.json (added)
  "RateLimiting": {
    "RequestsPerMinute": 300,
    "AuthRequestsPerMinute": 10
  },
```

One consequence you already know from lesson 06. Every integration and browser test signs in. With ten attempts a minute, the tests would be refused: run them now and dozens fail, with 429. The test factory must raise both limits, in `ConfigureWebHost`, next to the other settings:

```csharp
// tests/Yasda.Integration.Tests/CustomWebAppFactory.cs (added, in ConfigureWebHost)
        builder.UseSetting("RateLimiting:RequestsPerMinute", "100000");
        builder.UseSetting("RateLimiting:AuthRequestsPerMinute", "100000");
```

The browser tests start the app with `RateLimiting__AuthRequestsPerMinute=1000` and `RateLimiting__RequestsPerMinute=100000`: the same few people use the app all through a run, and the normal limits would slow them down.

## 5. Encrypted sign-in keys

In lesson 06 we stored the keys that sign cookies in a table (`data_protection_keys`) so sessions survive a restart. They are stored *as they are*. Anyone who gets a copy of that table (a backup left on a shared drive, a stolen database dump) can sign a cookie for any user, the Admin included, without ever knowing a password.

ASP.NET Core can **encrypt the keys at rest** with a certificate: before a key is written to the table, it is encrypted with the certificate's public key. Reading it back needs the certificate's private key, which is a file on the server and not in the database. A copy of the table alone is now ciphertext.

```csharp
// src/Modules/Identity/Yasda.Modules.Identity/IdentityModule.cs (changed, in AddIdentityModule)
// Before:
//         services.AddDataProtection()
//             .SetApplicationName("Yasda")
//             .PersistKeysToDbContext<YasdaIdentityDbContext>();
// After:
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("Yasda")
            .PersistKeysToDbContext<YasdaIdentityDbContext>();

        // The keys live in a table the app can read. Encrypted with a certificate, a copy of that table alone
        // (a backup, a stolen dump) can't be used to forge a sign-in.
        var certificatePath = config["DataProtection:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(certificatePath))
            dataProtection.ProtectKeysWithCertificate(
                X509CertificateLoader.LoadPkcs12FromFile(certificatePath, config["DataProtection:CertificatePassword"]));
        else if (config.GetValue("DataProtection:RequireCertificate", true))
            throw new InvalidOperationException(
                "Set DataProtection:CertificatePath and DataProtection:CertificatePassword: sign-in keys must be encrypted at rest.");
```

`AddIdentityModule` now needs the configuration, so its signature becomes `AddIdentityModule(this IServiceCollection services, IConfiguration config)`. It also needs `using System.Security.Cryptography.X509Certificates;` at the top, and `Program.cs` passes the configuration in:

```csharp
// src/Yasda.Api/Program.cs (changed)
// Before: builder.Services.AddIdentityModule();
// After:
builder.Services.AddIdentityModule(builder.Configuration);
```

Look at the `else if`. **The application refuses to start without a certificate**, unless an installation explicitly says `RequireCertificate: false`. That is the secure default: a forgotten setting is a loud failure on the first run, not a quiet hole for years. Development says it is fine in `appsettings.Development.json`, and the tests run as Development:

```json
// src/Yasda.Api/appsettings.json (added)
  "DataProtection": {
    "CertificatePath": "",
    "CertificatePassword": "",
    "RequireCertificate": true
  },
```

```json
// src/Yasda.Api/appsettings.Development.json (added)
  "DataProtection": {
    "RequireCertificate": false
  },
```

A **PKCS#12** (`.pfx`) file holds a certificate together with its private key, protected by a password. `X509CertificateLoader.LoadPkcs12FromFile` reads it. Lesson 33 makes the real one for a server. To see this work on your machine today, .NET itself can make a test certificate:

```bash
dotnet dev-certs https --export-path ./dataprotection.pfx --password test-only-password
```

Put `*.pfx` in `.gitignore` before you make it. A private key in a repository is a private key published.

## 6. How long a sign-in lasts

Everything so far protects the door. This part is about the keys we hand out once someone is through it. There are two kinds. The browser app gets a **cookie**, which the browser sends back by itself. A script or another application can sign in without a cookie by calling `POST /api/auth/login` with no `useCookies` setting: it receives a **bearer token** (a long text it must send in an `Authorization` header) and a **refresh token** it can trade for a new one. ASP.NET Core Identity gives us both without a line from us, and both come with lifetimes that suit a demo: an hour for the access token, fourteen days for the refresh token.

A token is a password you carry in your hand: whoever holds it is you, until it expires. So we shorten the lifetimes, and put the numbers in configuration, with the cookie's, so an installation can choose:

```csharp
// src/Modules/Identity/Yasda.Modules.Identity/IdentityModule.cs (changed, in AddIdentityModule)
// Add at the top: using Microsoft.AspNetCore.Authentication.BearerToken;
// Before the cookie's settings:
        var auth = config.GetSection("Auth");
        services.Configure<BearerTokenOptions>(IdentityConstants.BearerScheme, options =>
        {
            options.BearerTokenExpiration = TimeSpan.FromMinutes(auth.GetValue("AccessTokenMinutes", 15));
            options.RefreshTokenExpiration = TimeSpan.FromDays(auth.GetValue("RefreshTokenDays", 7));
        });
// And in the cookie's settings, one line changes:
// Before: options.ExpireTimeSpan = TimeSpan.FromHours(8);
// After:
            options.ExpireTimeSpan = TimeSpan.FromHours(auth.GetValue("CookieHours", 8));
```

```json
// src/Yasda.Api/appsettings.json (added)
  "Auth": {
    "AccessTokenMinutes": 15,
    "RefreshTokenDays": 7,
    "CookieHours": 8
  },
```

`auth.GetValue("AccessTokenMinutes", 15)` reads a number, and falls back to the second argument when the setting is missing, so an installation that never mentions `Auth` gets the short lifetimes. A person who stays active keeps their cookie alive (it is a **sliding** expiration, set in lesson 06), and a person who walks away is signed out after eight hours of nothing. Fifteen minutes is short for a token; that is the point, because a client that holds a refresh token trades it for a new access token without bothering anyone.

## 7. Retention: deleting what we no longer need

Everything above defends data we hold. The last defence is to hold less. **Retention** is the rule for how long. Ours has three parts, in the order they were decided:

- **Closed tickets are kept forever by default.** Deleting someone's data is not something to start doing by surprise.
- **An Admin may set a number of days** after which a closed or cancelled ticket is deleted, with its messages, its files and its SLA clock.
- **Only counts are logged**, never what was in a ticket. A log line that says "deleted ticket 42: printer broken, Rita Cruz" would be the data we just deleted, kept in a log.

This is what data protection law asks for in many places, under the name of *data minimization*: do not keep personal data longer than you need it. The Philippines' Data Privacy Act is one example. Check what applies where you work. We build the mechanism and the Admin chooses the number.

### The setting

The automatic rules of lesson 26 are one row of settings, and retention is a fourth number on it. The change is small, but it touches seven places. In order:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/AutomationSettings.cs (changed)
// New constant and property:
    public const int SuggestedDeleteClosedDays = 730;
    public int? DeleteClosedAfterDays { get; private set; }
// Change: before
//     public void Change(int? closeResolvedAfterDays, int? remindPendingAfterDays, int? closePendingAfterDays, UserId by, string byName, DateTime nowUtc)
// after
    public void Change(int? closeResolvedAfterDays, int? remindPendingAfterDays, int? closePendingAfterDays, int? deleteClosedAfterDays,
        UserId by, string byName, DateTime nowUtc)
// and in its body:
        DeleteClosedAfterDays = deleteClosedAfterDays;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Automation/AutomationSettingsFeatures.cs (changed)
// The DTO, the command and the request each gain a last number:
internal sealed record AutomationSettingsDto(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays, int? DeleteClosedAfterDays,
    DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);
internal sealed record ChangeAutomationSettingsCommand(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays,
    int? DeleteClosedAfterDays);
internal sealed record ChangeAutomationSettingsRequest(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays,
    int? DeleteClosedAfterDays);
// in the validator: two constants and one rule
    private const int FewestRetentionDays = 30;
    private const int MostRetentionDays = 3650;
        RuleFor(x => x.DeleteClosedAfterDays).InclusiveBetween(FewestRetentionDays, MostRetentionDays).When(x => x.DeleteClosedAfterDays is not null);
// the handler passes it on: settings.Change(cmd.CloseResolvedAfterDays, cmd.RemindPendingAfterDays, cmd.ClosePendingAfterDays, cmd.DeleteClosedAfterDays, ...)
// and the endpoint builds the command with body.DeleteClosedAfterDays as its last argument.
```

The range of thirty days to ten years is on purpose. A rule that deletes tickets one day after they close is a typo, not a policy, and the validator says so before it becomes a disaster.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (changed, in the automation settings' check constraint)
// Before: ... AND (close_pending_after_days IS NULL OR close_pending_after_days > 0)");
// After:
                    "AND (remind_pending_after_days IS NULL OR remind_pending_after_days > 0) AND (close_pending_after_days IS NULL OR close_pending_after_days > 0) " +
                    "AND (delete_closed_after_days IS NULL OR delete_closed_after_days > 0)");
```

```bash
dotnet ef migrations add AddRetention --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

EF Core writes one new nullable column, `delete_closed_after_days`, on `automation_settings`, and replaces the check constraint. Nothing to edit. The read function returns that column too, so it changes (new `RETURNS TABLE`, so drop and create):

```sql
-- tickets.get_automation_settings.v2.sql: copy v1 and add the column
-- RETURNS TABLE: ... close_pending_after_days integer, delete_closed_after_days integer,
-- SELECT:        ... s.close_pending_after_days, s.delete_closed_after_days,
```

```bash
dotnet ef migrations add AddRetentionFunction --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Migrations/<timestamp>_AddRetentionFunction.cs (the file EF Core made; replace its content)
using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Tickets.Infrastructure.Migrations
{
    // The settings function returns one more column, so it is dropped and created again.
    public partial class AddRetentionFunction : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddRetentionFunction).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION tickets.get_automation_settings();");
            migrationBuilder.Sql(Sql("tickets.get_automation_settings.v2.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION tickets.get_automation_settings();");
            migrationBuilder.Sql(Sql("tickets.get_automation_settings.v1.sql"));
        }
    }
}
```

### The ticket says it is going, and Sla forgets it

Deleting a ticket in Tickets is not enough: Sla has a clock for it, and the clock's table has no foreign key to a ticket, since Sla is another island. So Tickets *announces* the deletion, and Sla deletes its own clock when it hears it. This is the same pattern as every cross-module reaction since lesson 13.

First the domain event, the integration event on Tickets' service window, and the ticket's method. The method refuses a ticket that is not finished: retention must never be a way to delete work in progress.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/TicketEvents.cs (added)
internal sealed record TicketDeletedEvent(TicketId TicketId, DateTime DeletedUtc) : IDomainEvent;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets.Contracts/TicketEvents.cs (added)
// The ticket was deleted for good (the retention rule): whoever kept something about it can forget it too.
public sealed record TicketDeleted(long TicketId, DateTime DeletedUtc) : IIntegrationEvent;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ticket.cs (added)
    // The retention rule is about to delete this ticket for good. Only a ticket that is over (closed or cancelled) can go. The caller
    // removes the row, and the event tells the other modules to forget the ticket too.
    public void MarkDeleted(DateTime nowUtc)
    {
        if (!IsFinished)
            throw new DomainException(TicketsErrors.InvalidTransition, $"Can't delete a ticket that is {Status.ToString().ToLowerInvariant()}; only one that is closed or cancelled.");

        Raise(new TicketDeletedEvent(Id, nowUtc));
    }
```

`Raise` only *records* the event on the ticket. It is written to the outbox in the same save that removes the ticket's row, which is how the announcement can never be lost or sent for a ticket that was not really deleted (lesson 13's turnstile). The handler that turns the domain event into the integration event is the same three lines as its neighbors:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Events/PublishTicketEvents.cs (added)
internal sealed class PublishTicketDeleted(IIntegrationEventPublisher publisher) : IDomainEventHandler<TicketDeletedEvent>
{
    public async Task HandleAsync(TicketDeletedEvent domainEvent, CancellationToken ct)
    {
        await publisher.PublishAsync(new TicketDeleted(domainEvent.TicketId.Value, domainEvent.DeletedUtc), ct);
    }
}
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added)
        services.AddScoped<IDomainEventHandler<TicketDeletedEvent>, PublishTicketDeleted>();
```

And on the Sla side, the listener. A clock that is already gone (the message came twice, since delivery is at least once) is nothing to do:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Features/Events/ClockEventHandlers.cs (added)
// The ticket is gone for good: so is its clock. A clock already gone (the message came twice) is nothing to do.
internal sealed class DeleteClockOnTicketDeleted(SlaDbContext db) : IIntegrationEventHandler<TicketDeleted>
{
    public async Task HandleAsync(TicketDeleted integrationEvent, CancellationToken ct)
    {
        var id = new TicketId(integrationEvent.TicketId);
        var clock = await db.Clocks.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (clock is null) return;

        db.Clocks.Remove(clock);
        await db.SaveChangesAsync(ct);
    }
}
```

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/SlaModule.cs (added)
        services.AddScoped<IIntegrationEventHandler<TicketDeleted>, DeleteClockOnTicketDeleted>();
```

### The runner deletes

The runner of lesson 26 gets a fourth rule. Here is the new method, and the changes around it:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Automation/TicketAutomation.cs (changed)
// The result gains a fourth count:
internal sealed record AutomationResult(int Closed, int Reminded, int Cancelled, int Deleted);

// The runner now needs to delete files too:
internal sealed class TicketAutomationRunner(TicketsDbContext db, IAttachmentStore files, TimeProvider time)

// In RunAsync, after the other three rules:
        var deleted = 0;
        if (settings.DeleteClosedAfterDays is not null) deleted = await DeleteOldTicketsAsync(settings.DeleteClosedAfterDays.Value, now, ct);

        return new AutomationResult(closed, reminded, cancelled, deleted);
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Automation/TicketAutomation.cs (added)
    // The retention rule: a ticket that has been over (closed or cancelled) for the chosen number of days is deleted for good, with
    // its messages and files, because nobody needs to keep a stranger's problem forever. Only the number of tickets and files is logged,
    // never what was in them. The files go after the rows: a failure in between leaves a file nobody points to, which does no harm.
    private async Task<int> DeleteOldTicketsAsync(int days, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddDays(-days);
        var tickets = await db.Tickets
            .Where(t => (t.Status == TicketStatus.Closed && t.ClosedUtc <= cutoff) || (t.Status == TicketStatus.Cancelled && t.UpdatedUtc <= cutoff))
            .OrderBy(t => t.Id).Take(BatchSize).ToListAsync(ct);

        var done = 0;
        foreach (var ticket in tickets)
        {
            var fileNames = new List<Guid>();
            foreach (var attachment in ticket.Attachments)
                fileNames.Add(attachment.StoredName);

            ticket.MarkDeleted(now);
            db.Tickets.Remove(ticket);
            var copy = await db.TicketSlas.SingleOrDefaultAsync(s => s.TicketId == ticket.Id, ct);
            if (copy is not null) db.TicketSlas.Remove(copy);

            if (!await TrySaveAsync(ct)) continue;
            foreach (var fileName in fileNames)
                files.Delete(fileName);
            done++;
        }
        return done;
    }
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Automation/TicketAutomation.cs (changed, in the service's log line)
                if (result.Closed + result.Reminded + result.Cancelled + result.Deleted > 0)
                    log.LogInformation("Automatic rules: {Closed} closed, {Reminded} reminded, {Cancelled} cancelled, {Deleted} deleted",
                        result.Closed, result.Reminded, result.Cancelled, result.Deleted);
```

Read `DeleteOldTicketsAsync` as the order of events for one ticket:

1. **Find the old ones.** A closed ticket counts from `ClosedUtc`, a cancelled one from its last change (`UpdatedUtc`), since nothing happens to a cancelled ticket after that. At most 100 a pass (`BatchSize`), so one run never holds the database for long. The next run takes the next hundred.
2. **Write down the file names first.** After the row is removed, the attachments (they are the ticket's children) are gone from the model, and we would have no way to know which files to delete.
3. **`MarkDeleted`, remove the row, remove the ticket's copy of the SLA numbers.** The ticket's messages and attachments go with it, because they are owned by the ticket (the `OwnsMany` of lessons 11 and 28 cascades the delete).
4. **Save, in a single transaction.** The removal, the removal of the copy and the outbox message are one commit or nothing.
5. **Only after the save succeeded, delete the files.** If the save failed (somebody changed the ticket at the same time, `TrySaveAsync` returns `false`), we leave the ticket and its files alone, and the next pass looks at it again. If deleting a *file* fails after a good save, we are left with a file nobody points to, which is waste and not a leak.

That is the same order the attachments' handlers followed in lesson 28, and for the same reason: the harmless leftover is always a file.

### The screen

The rule goes on the same page as the other three (lesson 26's "Automatic rules"), in its own fieldset, with the warning where an Admin cannot miss it:

```razor
@* src/Yasda.Web/Pages/Admin/Automation.razor (added, after the other rules' fieldsets) *@
        <fieldset>
            <legend>Delete old tickets</legend>
            <div class="check">
                <InputCheckbox id="delete-on" @bind-Value="_deleteOn" />
                <label for="delete-on">Delete a ticket, with its messages and files, a long time after it was closed or cancelled</label>
            </div>
            @if (_deleteOn)
            {
                <div class="field">
                    <label for="delete-days">Days after it was closed or cancelled</label>
                    <InputNumber id="delete-days" @bind-Value="_deleteDays" min="30" max="3650" aria-describedby="delete-hint" />
                    <span id="delete-hint" class="hint">This cannot be undone: the ticket, its conversation and its files are gone, and so are its numbers in the reports. Without this rule, closed tickets are kept forever. Check what the law asks of you where you work; 730 days is two years.</span>
                </div>
            }
        </fieldset>
```

```csharp
// src/Yasda.Web/Pages/Admin/Automation.razor (changed, in @code)
    private bool _deleteOn;
    private int _deleteDays = 730;
// when the settings load:
        _deleteOn = settings.DeleteClosedAfterDays is not null;
        if (settings.DeleteClosedAfterDays is not null) _deleteDays = settings.DeleteClosedAfterDays.Value;
// when they are saved:
        int? delete = null;
        if (_deleteOn) delete = _deleteDays;
        // ... and the body sent to the API gains:  deleteClosedAfterDays = delete
```

```csharp
// src/Yasda.Web/Models/Models.cs (changed)
// Before: public sealed record AutomationSettings(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays, DateTime UpdatedUtc, string UpdatedByName);
// After:
public sealed record AutomationSettings(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays, int? DeleteClosedAfterDays,
    DateTime UpdatedUtc, string UpdatedByName);
```

The three automatic rules of lesson 26 suggested a number (7, 7, 14). The retention rule suggests 730 days, two years, and the hint says where that came from, and that the Admin's own law decides.

## 8. The matrix: every endpoint, every role

This is the test the whole lesson stands on. Our API has about ninety endpoints. Each has a rule: signed-in people only, or Admins only, or team leads and Admins. We have tests for the important ones. But a rule that is tested for ninety endpoints *today* says nothing about the ninety-first that someone adds next month and forgets to lock.

So we do not list the endpoints. We ask the running application for its own list, and test every one:

```csharp
// tests/Yasda.Integration.Tests/SecurityMatrixTests.cs
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Integration.Tests;

// Every /api endpoint against every role. The endpoints are read from the running app itself, so a new endpoint is in the matrix the
// moment it exists: it has to require a sign-in (or be on the short list of open ones below), and a person whose role the endpoint
// doesn't allow is refused with 403 and a signed-out visitor with 401. Only the refusals are requested, so no request changes anything.
[Collection("Integration")]
public partial class SecurityMatrixTests(CustomWebAppFactory factory)
{
    // The sign-in, password and health pages are the only things a signed-out visitor may use.
    private static readonly string[] OpenEndpoints =
    [
        "/api/auth/login", "/api/auth/refresh", "/api/auth/forgotPassword", "/api/auth/resetPassword", "/api/auth/confirmEmail",
        "/api/auth/resendConfirmationEmail", "/api/errors", "/api/errors/", "/api/errors/{code}",
        // Open, and refused by its own filter: staff accounts are made by an Admin, never by self sign-up (see the test below).
        "/api/auth/register",
    ];

    private static readonly (string Role, string Email)[] People =
    [
        (Roles.Requester, "requester@yasda.local"), (Roles.Agent, "agent@yasda.local"), (Roles.TeamLead, "lead@yasda.local"),
        (Roles.KbEditor, "editor@yasda.local"), (Roles.Admin, "admin@yasda.local"),
    ];

    private sealed record ApiEndpoint(string Template, string Method, string[][] RoleSets, bool RequiresSignIn);

    private List<ApiEndpoint> Endpoints()
    {
        var source = factory.Services.GetRequiredService<EndpointDataSource>();
        var found = new List<ApiEndpoint>();
        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            var template = endpoint.RoutePattern.RawText ?? "";
            if (!template.StartsWith("/api/", StringComparison.Ordinal)) continue;

            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
            if (methods.Count == 0) continue;
            var roleSets = RoleSetsOf(endpoint);
            var requiresSignIn = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any() || endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>().Any();
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null) requiresSignIn = false;

            foreach (var method in methods)
                found.Add(new ApiEndpoint(template, method, roleSets, requiresSignIn));
        }
        return found;
    }

    // Each list is one restriction ("these roles only"); a person needs to be in every list the endpoint has.
    private static string[][] RoleSetsOf(RouteEndpoint endpoint)
    {
        var sets = new List<string[]>();
        foreach (var data in endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>())
        {
            if (!string.IsNullOrEmpty(data.Roles)) sets.Add(data.Roles.Split(',', StringSplitOptions.TrimEntries));
        }
        foreach (var policy in endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>())
        {
            foreach (var requirement in policy.Requirements.OfType<Microsoft.AspNetCore.Authorization.Infrastructure.RolesAuthorizationRequirement>())
                sets.Add(requirement.AllowedRoles.ToArray());
        }
        return sets.ToArray();
    }

    // A request like a browser's: JSON-bodied calls carry a content type. Without one a body-bound endpoint isn't even matched (the
    // router answers 404), so it would never reach the sign-in and role checks this matrix is about.
    private static HttpRequestMessage RequestFor(ApiEndpoint endpoint)
    {
        var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), Address(endpoint.Template));
        if (endpoint.Method is "POST" or "PUT" or "PATCH")
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        return request;
    }

    private static string Address(string template)
    {
        return PlaceholderPattern().Replace(template, "1");
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex PlaceholderPattern();

    private static bool MayUse(ApiEndpoint endpoint, string role)
    {
        foreach (var set in endpoint.RoleSets)
        {
            if (!set.Contains(role)) return false;
        }
        return true;
    }

    [Fact]
    public void The_matrix_covers_the_whole_api()
    {
        var endpoints = Endpoints();

        endpoints.Count.Should().BeGreaterThan(80, "the API has dozens of endpoints; the matrix must really have read them");
        endpoints.Should().Contain(e => e.RoleSets.Length > 0, "some endpoints are for one role only");
    }

    [Fact]
    public async Task Self_sign_up_is_refused_even_though_the_identity_endpoint_is_open()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register", new { email = "intruder@example.com", password = "Password123!" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void Every_api_endpoint_requires_a_sign_in_unless_it_is_on_the_short_list_of_open_ones()
    {
        var open = Endpoints().Where(e => !e.RequiresSignIn).Select(e => e.Template).Distinct().ToList();

        open.Should().BeSubsetOf(OpenEndpoints, "an endpoint nobody guards is a hole; if it really is meant to be open, say so in OpenEndpoints");
    }

    [Fact]
    public async Task A_signed_out_visitor_gets_401_from_every_guarded_endpoint()
    {
        var client = factory.CreateClient();
        var failures = new List<string>();

        foreach (var endpoint in Endpoints().Where(e => e.RequiresSignIn))
        {
            var response = await client.SendAsync(RequestFor(endpoint));
            if (response.StatusCode != HttpStatusCode.Unauthorized) failures.Add($"{endpoint.Method} {endpoint.Template} answered {(int)response.StatusCode}");
        }

        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task A_person_whose_role_an_endpoint_does_not_allow_gets_403()
    {
        var failures = new List<string>();
        var refused = 0;
        foreach (var (role, email) in People)
        {
            var client = await factory.ClientFor(email);
            foreach (var endpoint in Endpoints().Where(e => e.RequiresSignIn && !MayUse(e, role)))
            {
                var response = await client.SendAsync(RequestFor(endpoint));
                refused++;
                if (response.StatusCode != HttpStatusCode.Forbidden) failures.Add($"{role}: {endpoint.Method} {endpoint.Template} answered {(int)response.StatusCode}");
            }
        }

        failures.Should().BeEmpty();
        refused.Should().BeGreaterThan(150, "most roles are refused by most role-restricted endpoints");
    }
}
```

Four ideas make it work.

- **`EndpointDataSource` is the app's own routing table.** ASP.NET Core keeps every route, with its metadata: its HTTP method, and the `[Authorize]` and role requirements we attached. The test asks the factory's real application for it (`factory.Services.GetRequiredService<EndpointDataSource>()`) and reads, for each `/api` endpoint, whether it needs a sign-in and which roles it allows. A new endpoint is in the matrix the moment it exists.
- **Open endpoints are a list the test owns.** `OpenEndpoints` is the short list of addresses a signed-out visitor may use: sign-in, the password flows, the error catalog. The test `Every_api_endpoint_requires_a_sign_in_unless_it_is_on_the_short_list_of_open_ones` fails when an endpoint is open and is *not* on that list. To open a new endpoint, a developer must edit this list, in code review, on purpose.
- **Only refusals are requested.** The test sends each endpoint a request it expects to be *refused*: with no sign-in (401), and with every role that endpoint does not allow (403). A refused request changes nothing, so the matrix is safe to run against a real database.
- **A body for those that bind one.** A `POST`, `PUT` or `PATCH` endpoint that expects a JSON body is only *matched* by the router when the request says it carries JSON. Without it the router answers 404 and the request never reaches the sign-in check. So `RequestFor` gives them `{}` as `application/json`. The sign-in and role checks run before the body is read, so an empty object is enough to reach them.

`MayUse` is the matrix's own opinion of who is allowed: a person must be in *every* role list the endpoint has (some endpoints are guarded twice). Everyone outside it must be refused.

`The_matrix_covers_the_whole_api` is the test of the test. It asserts there are more than eighty endpoints and that some are for one role only. If the matrix ever read an empty list because the routing table changed shape, every other test would pass vacuously. A test that cannot fail is the most dangerous kind, so this one makes sure the others are really looking.

And one honest oddity: `/api/auth/register` is *open* (the identity API maps it) and answers 404 by a filter of its own (lesson 06), because accounts are made by an Admin. `Self_sign_up_is_refused_even_though_the_identity_endpoint_is_open` checks the refusal separately.

## How a request flows

```mermaid
sequenceDiagram
    participant B as Browser
    participant H as HTTPS redirect, HSTS
    participant S as Security headers
    participant C as CORS
    participant A as Authentication
    participant R as Rate limiter
    participant Z as Authorization
    participant E as Endpoint
    B->>H: GET http://desk/api/tickets
    H-->>B: 307 to https://desk/api/tickets
    B->>H: GET https://desk/api/tickets (cookie)
    H->>S: add five headers and the API's CSP
    S->>C: no other origin allowed
    C->>A: who is this? (cookie)
    A->>R: partition = this user's id
    R->>R: 300 a minute: within budget?
    R->>Z: role allowed for this endpoint?
    Z->>E: 401 if nobody, 403 if the wrong role, otherwise the handler
    E-->>B: answer with nosniff, frame, referrer and permissions headers
```

## Mistakes to avoid

- Adding `RequireAuthorization` "to the important ones". The default must be locked, and the test must say so.
- Turning HSTS on in development. A browser will then refuse plain HTTP on `localhost` for a year, in every project.
- Trusting `X-Forwarded-Proto` from anyone. Only a proxy you control may set it, which is why the setting lives in the proxy's deployment.
- A CSP with `'unsafe-inline'` or `'unsafe-eval'` "to make it work". That is the policy not working. Fix the page.
- Partitioning the sign-in limit by user. The guesser has no user yet. Partition by address.
- Letting the app start with no certificate for the sign-in keys. A missing setting should be a loud failure.
- Committing the `.pfx`. A private key in a repository is a private key published.
- Logging what was in a deleted ticket. The log line would be the data you just deleted.
- Deleting the file before the row. A crash then leaves a ticket whose attachment is gone.
- Letting retention delete an open ticket. `MarkDeleted` refuses it, and a test says so.

## 9. Prove it: locks, headers and a rule that deletes

### The matrix

The three tests that run it are in the file above. Read `A_person_whose_role_an_endpoint_does_not_allow_gets_403` once more: it asks every role about every endpoint that role may not use. **Make it fail once.** Open any endpoint file, for example `RemoveAttachmentEndpoint`, and delete `.RequireAuthorization()` from the end of `MapDelete`. Run the matrix. One test fails, with the endpoint's name in the message: `Every_api_endpoint_requires_a_sign_in_unless_it_is_on_the_short_list_of_open_ones`, because the endpoint is now open and is not on the list. The other matrix tests do not notice: they only visit endpoints that claim to be guarded, and this one no longer claims it. That is why the open list is its own test. Put the line back.

### The headers

Lesson 15's `PlatformTests` has a test called `Responses_carry_a_trace_id`. It grows: it is renamed to `Responses_carry_security_headers_and_a_trace_id` and checks the headers too. The second test is new:

```csharp
// tests/Yasda.Integration.Tests/PlatformTests.cs (changed: the lesson 15 test is replaced by these two)
    [Fact]
    public async Task Responses_carry_security_headers_and_a_trace_id()
    {
        var response = await (await factory.ClientFor("agent@yasda.local")).GetAsync("/api/auth/me");

        response.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().ContainSingle("DENY");
        response.Headers.GetValues("X-Trace-Id").Single().Should().HaveLength(32);
    }

    [Fact]
    public async Task Pages_and_api_get_different_content_security_policies()
    {
        var client = factory.CreateClient();
        var pageCsp = (await client.GetAsync("/")).Headers.GetValues("Content-Security-Policy").Single();
        var apiCsp = (await client.GetAsync("/api/auth/me")).Headers.GetValues("Content-Security-Policy").Single();

        pageCsp.Should().Contain("script-src 'self' 'wasm-unsafe-eval'").And.NotContain("unsafe-inline");
        apiCsp.Should().StartWith("default-src 'none'");
    }
```

**Make it fail once.** In the middleware, add `'unsafe-inline'` to the page's `script-src`. The second test fails on `.NotContain("unsafe-inline")`, which is the line that makes the policy hard to loosen by accident. Put it back.

Lesson 28's download test promised one more line. Now that the header exists, the test of a download's safe headers can check it. In `AttachmentTests.A_file_is_added_listed_and_downloaded_with_safe_headers`, after the `Content-Disposition` checks, add:

```csharp
// tests/Yasda.Integration.Tests/AttachmentTests.cs (added to A_file_is_added_listed_and_downloaded_with_safe_headers)
        download.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
```

### The rate limit

```csharp
// tests/Yasda.Integration.Tests/OperationsTests.cs (added)
    [Fact]
    public async Task Too_many_sign_in_attempts_get_429()
    {
        await using var strict = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:AuthRequestsPerMinute", "3"));
        var client = strict.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
            statuses.Add((await client.PostAsJsonAsync("/api/auth/login", new { email = "agent@yasda.local", password = "wrong-password!" })).StatusCode);

        statuses.Should().Equal(HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized,
            HttpStatusCode.TooManyRequests);
    }
```

`WithWebHostBuilder` starts a second copy of the app with one setting changed, here a budget of three. The first three wrong passwords answer 401, and the fourth is 429. **Make it fail once.** Delete `.RequireRateLimiting(RateLimitPolicies.Auth)` from the identity group. All four answer 401, and the test fails on the last. Put it back.

### Retention

The retention tests work as lesson 26's did: they move a ticket's dates into the past in the database (time cannot be moved forward), run the rules themselves, and always switch the rule off again, because the tests share one database. The test that proves the whole feature:

```csharp
// tests/Yasda.Integration.Tests/RetentionTests.cs (new, abridged: the helpers SetRetention, RunRules, ClosedTicketWithAFile and RowExists are in the reference build)
    [Fact]
    public async Task An_old_closed_ticket_is_deleted_with_its_messages_files_and_clock_and_a_newer_one_is_kept()
    {
        var old = await ClosedTicketWithAFile(closedDaysAgo: 800);
        var recent = await ClosedTicketWithAFile(closedDaysAgo: 100);
        var filesBefore = Directory.GetFiles(factory.AttachmentsDirectory).Length;
        try
        {
            await SetRetention(730);

            var result = await RunRules();

            result.Deleted.Should().BeGreaterThanOrEqualTo(1);
            (await RowExists("tickets.ticket", "id", old)).Should().BeFalse();
            (await RowExists("tickets.ticket_message", "ticket_id", old)).Should().BeFalse();
            (await RowExists("tickets.ticket_attachment", "ticket_id", old)).Should().BeFalse();
            (await RowExists("tickets.ticket_sla", "ticket_id", old)).Should().BeFalse();
            (await RowExists("tickets.ticket", "id", recent)).Should().BeTrue();
            Directory.GetFiles(factory.AttachmentsDirectory).Length.Should().BeLessThan(filesBefore, "the old ticket's file goes with it");
            await Waiting.OutboxesAreDrainedAsync(factory.OpenDatabase());
            (await Waiting.Eventually(async () => await RowExists("sla.sla_clock", "ticket_id", old), exists => !exists)).Should().BeFalse("its SLA clock goes too");
        }
        finally
        {
            await SetRetention(null);
        }
    }
```

Every layer is checked: the ticket, its messages, its attachment rows, its SLA copy in Tickets, the *file on disk*, and the clock in Sla, which is another module and arrives through the outbox (so the test waits for it with `Waiting.Eventually`). The newer ticket is untouched. **Make it fail once.** In `DeleteOldTicketsAsync`, delete the line `files.Delete(fileName);`. The file count assertion fails: the file is still on disk. Put it back. Then, in `MarkDeleted`, delete the `if (!IsFinished) throw ...` check, and the test `A_ticket_that_is_still_open_is_never_deleted_however_old` does not fail by itself, because the query filters by status first: the check is the second wall, not the first. That is what a second wall is for.

Two more places from earlier lessons stop compiling, and the compiler lists them. The lesson-26 tests change a little: the runner returns four counts, and the settings take four numbers. In the integration `AutomationTests`, `With_every_rule_off_nothing_happens` compares with `new AutomationResult(0, 0, 0)`, which becomes `new AutomationResult(0, 0, 0, 0)`. In the unit tests, every call `settings.Change(closeResolved, remind, closePending, by, name, now)` gets a `null` for the new number before `by`: `settings.Change(closeResolved, remind, closePending, null, by, name, now)`.

And the outbox's round-trip test (lesson 13) builds one sample of every event and fails when an event type is missing. Add the new event to its list of samples, and to the list of types:

```csharp
// tests/Yasda.Integration.Tests/OutboxTests.cs (added, next to the other Tickets events)
            new TicketsDomain.TicketDeletedEvent(ticketsId, at),
// ... and in the list of types:
            typeof(TicketsDomain.TicketDeletedEvent),
```

| Test | Why it matters |
|---|---|
| `SecurityMatrixTests.The_matrix_covers_the_whole_api` | A matrix that read nothing would pass everything |
| `Every_api_endpoint_requires_a_sign_in_unless_it_is_on_the_short_list_of_open_ones` | A new open endpoint must be added to a list on purpose |
| `A_signed_out_visitor_gets_401_from_every_guarded_endpoint` | Nobody signed in gets nothing, anywhere |
| `A_person_whose_role_an_endpoint_does_not_allow_gets_403` | Every role against every endpoint it may not use |
| `Self_sign_up_is_refused_even_though_the_identity_endpoint_is_open` | The one open endpoint that answers 404 |
| `PlatformTests.Responses_carry_security_headers_and_a_trace_id` | The headers are on API answers |
| `Pages_and_api_get_different_content_security_policies` | The page policy is strict and has no `unsafe-inline`; the API's is `none` |
| `OperationsTests.Too_many_sign_in_attempts_get_429` | The strict budget works, and the fourth is refused |
| `RetentionTests.With_the_rule_off_an_old_closed_ticket_stays` | Nothing is deleted until an Admin says so |
| `A_ticket_that_is_still_open_is_never_deleted_however_old` | Retention is only for finished tickets |
| `The_retention_days_have_a_sensible_range` | 5 and 4000 are refused; 30 is accepted |
| `The_retention_rule_is_off_until_it_is_switched_on_and_keeps_its_number` | The setting starts empty and takes a number |
| `A_closed_ticket_can_be_marked_deleted_and_says_so` | `MarkDeleted` raises `TicketDeletedEvent` |
| `A_cancelled_ticket_can_be_deleted_too` | A cancelled ticket is over as well |
| `A_ticket_that_is_not_over_cannot_be_deleted` | New, open, pending and resolved tickets are refused (`InvalidTransition`) |
| `An_admin_switches_the_retention_rule_on_with_its_warning_and_off_again` | The checkbox reveals the days, and the warning is on the screen |

## Let's run it!

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
dotnet run --project src/Yasda.Api
```

With the API running, look at the headers of any answer:

```bash
curl -s -D - -o /dev/null http://localhost:5264/api/errors
```

You should see `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a `Content-Security-Policy` starting `default-src 'none'`, and no `Server:` line. Now try eleven wrong passwords in a row, for an address that does not exist (so no real account gets locked out while you play):

```bash
for i in 1 2 3 4 5 6 7 8 9 10 11; do curl -s -o /dev/null -w "%{http_code} " -X POST http://localhost:5264/api/auth/login -H "Content-Type: application/json" -d '{"email":"nobody@yasda.local","password":"wrong-password!"}'; done; echo
```

```
401 401 401 401 401 401 401 401 401 401 429
```

The eleventh is refused. Wait a minute and it is allowed again.

A sign-in without a cookie gets a token that lives fifteen minutes:

```bash
curl -s -X POST http://localhost:5264/api/auth/login -H "Content-Type: application/json" -d '{"email":"agent@yasda.local","password":"Password123!"}'
```

The answer holds `"tokenType":"Bearer"`, `"expiresIn":900` (seconds), an `accessToken` and a `refreshToken`.

To see the certificate rule, start the API as `Production` with no certificate:

```bash
ASPNETCORE_ENVIRONMENT=Production dotnet run --project src/Yasda.Api --no-launch-profile
```

It stops with "Set DataProtection:CertificatePath and DataProtection:CertificatePassword: sign-in keys must be encrypted at rest." That is the design: a missing certificate is a loud failure on day one.

Finally, sign in as `admin@yasda.local`, open "Automatic rules", tick "Delete a ticket, with its messages and files...", and read the warning under the number before you decide anything.

## Let's check!

1. What does `X-Content-Type-Options: nosniff` stop, and which download did lesson 28 promise it for?
2. What is a Content-Security-Policy, and why does the API get `default-src 'none'` while the pages get a longer one?
3. Why does the page policy allow `'wasm-unsafe-eval'` but not `'unsafe-inline'`?
4. What does HSTS add that an HTTPS redirect does not, and why is it left out in development?
5. Why do we not trust `X-Forwarded-Proto` in the code, and where do we switch it on instead?
6. What is a CORS preflight, and what does our API answer it?
7. Why is the sign-in limit partitioned by address and the global limit by user?
8. Why must `UseRateLimiter` come after `UseAuthentication`?
9. What can a thief do with a copy of the key table when the keys are not encrypted, and what can they do when they are?
10. Why does the application refuse to start without a certificate, instead of warning?
11. Why does the retention rule write down a ticket's file names *before* it removes the ticket, and delete the files *after* the save?
12. Why does the matrix read the endpoints from `EndpointDataSource` and not from a list in the test?
13. Why does `The_matrix_covers_the_whole_api` exist, and what would happen without it?
14. Why is retention off by default, and why only counts, never contents, in the log?
15. Why do we shorten the lifetime of a bearer token, and where does an installation change it?

And that's where this lesson ends. Every door is locked and the test knows how many doors there are, browsers are told what they may do with what we send, guessing is slow, a stolen copy of the database cannot forge a sign-in, and an Admin can decide that we stop keeping what we no longer need. Next time, we put YASDA on a server: containers, a reverse proxy that gets its own certificate, a database role that cannot change the schema, nightly backups, and a restore we have actually tried. Good luck, developer!

---

← [Lesson 31 — Reports: are we keeping our promises?](31-reports.md) · Next: [Lesson 33 — Deploying with Podman: all of YASDA on one server](33-deploy.md) →
