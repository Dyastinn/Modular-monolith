# Lesson 33 — Deploying with Podman: All of YASDA on One Server

Good day, developer! For thirty-two lessons YASDA has lived on your computer, with a throwaway database and a window you can close. Today it moves to a server, where it has to start by itself, survive a reboot, keep its data safe from the people who use it, keep it safe from a crash, and be put back after a disaster. We will package the app into images, put a reverse proxy in front that gets its own HTTPS certificate, give the database two logins (one that can build tables and one that can only use them), encrypt the sign-in keys with a certificate, take nightly backups, and, the step people skip, *restore* one to prove it works. It takes about four hours, and most of it is typing a few files you will copy once and rarely change. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **Two database logins** | `yasda_owner` builds the schema and runs migrations. `yasda_app` can read and write rows and nothing else |
| **Migration bundles** | One small program per module that brings that module's schema up to date, run before each start |
| **A Dockerfile, two images** | `app` (YASDA itself) and `migrate` (the bundles), both built from the same source |
| **A Compose file** | All the parts and how they connect: database, migrations, app, reverse proxy, backups, an optional virus scanner |
| **Caddy** | The reverse proxy. It answers on ports 80 and 443, gets and renews a certificate by itself, and passes requests to the app |
| **Secrets** | A `.env` file for passwords and a certificate file for the sign-in keys, neither ever committed |
| **Backups and a restore** | Nightly dumps of the database and the attachments, 7 daily and 4 weekly, and a script that puts one back |

## Why we build it this way

### The pain: "it works on my machine" is not a deployment

You could copy the source to a server, install .NET and PostgreSQL by hand, and run `dotnet run`. It works, until the day you need to do it a second time. Then you find out how many things were in your head: which version of PostgreSQL, which settings, the order of the steps, the password you typed once.

Worse is what that setup does *wrong*. The app connects to the database as one powerful login, the same one that created the tables. If anyone ever finds a hole in the app, they can drop every table. The app applies its own migrations on start, so a bad migration takes the site down on a routine restart. And a backup is whatever you remember to do.

### The fix

- **Containers.** An **image** is a program plus everything it needs, frozen into one file (lesson 12). We build one for the app, one for the migrations, and use official ones for PostgreSQL and Caddy. A new server needs only Podman and the files in one folder.
- **Compose.** One file that says *which* containers, *in what order*, with *which settings*. `podman compose up` is the whole deployment, and the same command is the whole upgrade.
- **Two logins.** The app runs as `yasda_app`. If it is ever compromised, it cannot drop or alter a table, because it was never given that power.
- **Migrations as a step, not a side effect.** A one-shot container, `migrate`, runs first and exits. The app only starts if it succeeded.
- **A reverse proxy.** The app speaks plain HTTP inside the private network. Caddy is the only thing exposed to the world, and it handles HTTPS.
- **Backups with a tested restore.** The restore is a script, and the commands it uses are run by a test.

### Now, let's be honest about the cost here

- **One server is one point of failure.** Compose on one machine has no failover. If the machine dies, you restore from the backup onto a new one. For a service desk of a few hundred people that is a reasonable trade, and the restore is the thing that makes it so.
- **Backups on the same machine die with it.** The script writes to a folder on the host. Copy that folder somewhere else, too. A backup that dies with the server is no backup.
- **Secrets in a file.** `.env` is plain text on the server's disk, readable by its owner. That is fine for one server with `chmod 600`, and not enough for a company with a secrets manager.
- **Upgrades have a short outage.** The app restarts, and for a few seconds nobody gets an answer. A deployment with no downtime needs two copies of the app and something to switch between them, which is out of scope here.
- **Rootless Podman has small quirks.** The ones that bite are in the "Mistakes" section: file permissions, SELinux, and low port numbers. Docker has its own quirks. Neither is worse.

## 1. Podman and a Compose provider

Lesson 12 installed Podman. Compose needs one more piece: `podman compose` is a thin wrapper that hands the Compose file to a **compose provider**, a separate program. The simplest one is `podman-compose`.

| System | Command |
|---|---|
| Fedora | `sudo dnf install podman-compose` |
| Ubuntu | `sudo apt-get install -y podman-compose` |
| macOS | `brew install podman-compose` |
| Windows | Use WSL 2 with Ubuntu, and the Ubuntu line there |

Check that it works:

```bash
podman compose version
```

The output names the provider and its version. If you already use Docker, `docker compose` reads the same files, and everything below works with that word swapped.

One quirk is worth knowing now. **Rootless Podman** (the kind that does not need `sudo`) is not allowed to listen on ports below 1024 by default, and Caddy wants 80 and 443. For a real server, the simple fix is to allow it:

```bash
sudo sysctl -w net.ipv4.ip_unprivileged_port_start=80
echo 'net.ipv4.ip_unprivileged_port_start=80' | sudo tee /etc/sysctl.d/90-unprivileged-ports.conf
```

The first line is for now; the second keeps it after a reboot.

## 2. Two database logins

Here is the one-time setup for the database server, run as its superuser. Read it for the comments; they hold the reasoning.

```sql
-- deploy/postgres/create-roles.sql
-- One-time server setup, run as a PostgreSQL superuser:
--   psql -U postgres -v db=yasda -v owner_password='...' -v app_password='...' -f create-roles.sql
--
-- yasda_owner owns the database and runs migrations   → ConnectionStrings:YasdaDbMigrations
-- yasda_app   is what the web app connects as: rows only, no DDL → ConnectionStrings:YasdaDb
-- If the app is ever compromised, it cannot drop or alter a table.

CREATE ROLE yasda_owner LOGIN PASSWORD :'owner_password';
CREATE ROLE yasda_app   LOGIN PASSWORD :'app_password';

CREATE DATABASE :"db" OWNER yasda_owner;
\connect :db

REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
GRANT CONNECT ON DATABASE :"db" TO yasda_owner, yasda_app;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;

-- Everything yasda_owner creates from now on (i.e. every migration) is usable, but not changeable, by yasda_app.
ALTER DEFAULT PRIVILEGES FOR ROLE yasda_owner GRANT USAGE ON SCHEMAS TO yasda_app;
ALTER DEFAULT PRIVILEGES FOR ROLE yasda_owner GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO yasda_app;
ALTER DEFAULT PRIVILEGES FOR ROLE yasda_owner GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO yasda_app;
ALTER DEFAULT PRIVILEGES FOR ROLE yasda_owner GRANT EXECUTE ON FUNCTIONS TO yasda_app;
```

Three ideas make it work.

- **Two roles.** `yasda_owner` owns the database, so it can create tables, and it is who runs migrations. `yasda_app` is who the web app connects as.
- **`ALTER DEFAULT PRIVILEGES FOR ROLE yasda_owner`** is the clever line. It says: *everything `yasda_owner` creates from now on*, a table, a sequence, a function, is automatically usable by `yasda_app`: to read and write rows, use sequences, and run functions. Not to change them. A migration that adds a table next month needs no new `GRANT`, and the app still cannot drop it.
- **`REVOKE ... FROM PUBLIC`.** Every PostgreSQL database starts with the permission "anyone may connect" and "anyone may create objects in `public`". We take both away, so a login we did not create gets nothing.

Notice what the app is *not* given: the right to run `CREATE`, `ALTER` or `DROP`. That is not a promise in code, it is a fact in the database. It is also why the app has `Database:MigrateOnStartup` set to `false` outside development (lesson 05): the app could not migrate if it tried.

### The app's code: the owner's login for migrations and seeding

In production the migration bundles do the migrating, so the app never needs the owner's login. But we also run the app in development and in tests, where it migrates and seeds itself on start (`Database:MigrateOnStartup`, lesson 05). If the app did that as the owner and then served requests as the owner too, development would work in a way production never does, and a permission mistake would only show up on the server. We want the opposite: **development and tests use the same two logins as production.** The app serves as `yasda_app`, and only the migration and seed step uses `yasda_owner`.

Today that step uses the app's own `DbContext`, which is wired to the app's connection. We change what a module's database class takes. In `Data.cs`, the interface the host uses (lesson 05):

```csharp
// src/Shared/Yasda.Shared.BuildingBlocks/Abstractions/Data.cs (changed)
// Migrations and seeding take the schema owner's connection string, not the app's: the app's own login can change rows, never the schema.
public interface IModuleDatabase
{
    string Module { get; }
    string Schema { get; }
    // Before: Task MigrateAsync(CancellationToken ct);   Task SeedDevelopmentDataAsync(CancellationToken ct);
    // After:
    Task MigrateAsync(string ownerConnectionString, CancellationToken ct);
    Task SeedDevelopmentDataAsync(string ownerConnectionString, CancellationToken ct);
}
```

Each module's database class used to receive its `DbContext` from dependency injection, which is built on the app's connection. Now it opens a context of its own on the string it is given. Here is Sla's, the smallest, in full, because it shows the pattern:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Infrastructure/SlaDatabase.cs (changed: the whole file)
using Yasda.Shared.BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace Yasda.Modules.Sla.Infrastructure;

internal sealed class SlaDatabase : IModuleDatabase
{
    public string Module => "Sla";
    public string Schema => SlaDbContext.Schema;

    public async Task MigrateAsync(string ownerConnectionString, CancellationToken ct)
    {
        await using var db = Open(ownerConnectionString);
        await db.Database.MigrateAsync(ct);
    }

    // The policies are seeded by a migration (every installation needs them), so there is no sample data to add.
    public Task SeedDevelopmentDataAsync(string ownerConnectionString, CancellationToken ct)
    {
        return Task.CompletedTask;
    }

    private static SlaDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<SlaDbContext>();
        SlaDbContext.Configure(options, connectionString);
        return new SlaDbContext(options.Options);
    }
}
```

`Configure` is the static method each `DbContext` has had since lesson 05, which both the app and `dotnet ef` use, so building a context from a connection string is one line. The other three modules change the same way:

- **Tickets, Knowledge, Identity** drop the injected `db` from their constructors, and the two public methods start with `await using var db = Open(ownerConnectionString);`, so the rest of each method keeps using a variable called `db`. A private helper that used the old field (`SeedCategoriesAsync` in Tickets, `SeedTeamsAsync` in Identity) now takes the context as its first parameter: `SeedCategoriesAsync(db, ct)`. Tickets' `Open` is not `static` and also adds the registered interceptors (`options.AddInterceptors(interceptors)`, with `IEnumerable<IInterceptor> interceptors` in its constructor and `using Microsoft.EntityFrameworkCore.Diagnostics;`), so that sample tickets written by the seed still produce outbox rows and get SLA clocks like real ones. Identity's users are still created through `UserManager`, which uses the app's login: creating a user is a row, and a row is what the app may write.

And the host's `DatabaseStartup`, which passes the owner's string. It uses `ConnectionStrings:YasdaDbMigrations` when there is one, and falls back to the app's own string, so a plain development setup with one login keeps working:

```csharp
// src/Yasda.Api/DatabaseStartup.cs (changed: the whole file)
using Yasda.Shared.BuildingBlocks;
using Yasda.Shared.Infrastructure;

namespace Yasda.Api;

// Off by default (appsettings.json); on in Development and tests. Production applies migrations as a
// deployment step instead, so a bad migration can't take the site down on a routine restart.
internal static class DatabaseStartup
{
    public static async Task InitializeDatabaseAsync(this WebApplication app, CancellationToken ct = default)
    {
        var settings = app.Configuration.GetSection("Database");
        if (!settings.GetValue<bool>("MigrateOnStartup")) return;

        // Migrations need the schema owner; the app itself may run as a role that can only read and write rows.
        var ownerConnectionString = app.Configuration.GetConnectionString("YasdaDbMigrations");
        if (string.IsNullOrEmpty(ownerConnectionString))
            ownerConnectionString = app.Configuration.GetConnectionString("YasdaDb")!;
        await PostgresDatabase.EnsureExistsAsync(ownerConnectionString, ct);

        await using var scope = app.Services.CreateAsyncScope();
        var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseStartup");
        var modules = scope.ServiceProvider.GetServices<IModuleDatabase>().ToList();

        foreach (var module in modules)
        {
            await module.MigrateAsync(ownerConnectionString, ct);
            log.LogInformation("{Module} schema is up to date", module.Module);
        }

        if (!settings.GetValue<bool>("SeedDevelopmentData")) return;

        foreach (var module in modules)
            await module.SeedDevelopmentDataAsync(ownerConnectionString, ct);
        log.LogInformation("Development data seeded");
    }
}
```

Notice what `ownerConnection` used to do here in your project: open one connection, shared by every module. Now each module opens what it needs from the string. A string is also what `dotnet ef` and the migration bundles of the next step take, so everything that builds the schema speaks the same language.

### The tests: a server with two logins

The integration tests' factory (lesson 12) starts a PostgreSQL container and connects as its one login. We change it to do what the server will do: run `create-roles.sql`, migrate as the owner, and serve as the app. The script has to be in the container, and a line in the test project's `.csproj` copies it next to the tests:

```xml
<!-- tests/Yasda.Integration.Tests/Yasda.Integration.Tests.csproj (added) -->
    <None Include="..\..\deploy\postgres\create-roles.sql" Link="create-roles.sql" CopyToOutputDirectory="PreserveNewest" />
```

```csharp
// tests/Yasda.Integration.Tests/CustomWebAppFactory.cs (changed: the top of the class, in place of the one-login version of lesson 12)
// the same two roles as production. Migrations run as yasda_owner; the app and the tests connect as yasda_app.
public sealed class CustomWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Password123!";
    private const string Database = "yasda_test", OwnerPassword = "owner-test-only", AppPassword = "app-test-only";

    private readonly PostgreSqlContainer _postgres = TestDatabase.Container()
        .WithResourceMapping(new FileInfo(Path.Combine(AppContext.BaseDirectory, "create-roles.sql")), "/yasda/")
        .Build();

    // Where this run's attachments are stored; removed when the run ends.
    public string AttachmentsDirectory { get; } = Path.Combine(Path.GetTempPath(), $"yasda-test-attachments-{Guid.NewGuid():N}");

    public string ConnectionString { get; private set; } = default!;        // yasda_app: rows only
    public string OwnerConnectionString { get; private set; } = default!;   // yasda_owner: runs the migrations

    public async ValueTask InitializeAsync()
    {
        // The store makes the folder when the first file arrives; a test that counts files first must find it there.
        Directory.CreateDirectory(AttachmentsDirectory);
        await _postgres.StartAsync();
        var roles = await _postgres.ExecAsync(["psql", "-U", "postgres", "-v", "ON_ERROR_STOP=1", "-v", $"db={Database}",
            "-v", $"owner_password={OwnerPassword}", "-v", $"app_password={AppPassword}", "-f", "/yasda/create-roles.sql"]);
        if (roles.ExitCode != 0) throw new InvalidOperationException($"create-roles.sql failed: {roles.Stderr}");

        var server = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = Database };
        OwnerConnectionString = new NpgsqlConnectionStringBuilder(server.ConnectionString)
            { Username = "yasda_owner", Password = OwnerPassword }.ConnectionString;
        ConnectionString = new NpgsqlConnectionStringBuilder(server.ConnectionString)
            { Username = "yasda_app", Password = AppPassword }.ConnectionString;
    }

    // Runs a shell command inside the database container, as the tests of backup and restore need (pg_dump, pg_restore, psql). The
    // commands connect as yasda_owner, like the backup service does.
    public async Task<(long? ExitCode, string Output)> InDatabaseContainerAsync(string command)
    {
        var result = await _postgres.ExecAsync(["sh", "-c", $"export PGPASSWORD={OwnerPassword}; {command}"]);
        return (result.ExitCode, result.Stdout + result.Stderr);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        if (Directory.Exists(AttachmentsDirectory)) Directory.Delete(AttachmentsDirectory, recursive: true);
    }
```

```csharp
// tests/Yasda.Integration.Tests/CustomWebAppFactory.cs (changed: in ConfigureWebHost)
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:YasdaDb", ConnectionString);
        builder.UseSetting("ConnectionStrings:YasdaDbMigrations", OwnerConnectionString);
```

If your factory has a `Password` constant, keep your own line; only the part about the container and the two logins changes. Four things to see. `WithResourceMapping` puts the script inside the container before it starts. `InitializeAsync` runs it with `psql`, as the container's superuser, exactly as the production database does on its first start. Two connection strings come out of it, one for each login. And `ConfigureWebHost` gives the app both: `YasdaDb` for serving, `YasdaDbMigrations` for the start-up step you just wrote. From now on, every integration test in the course runs as `yasda_app`. If any query, any function, any migration produced something the app role cannot use, a test fails, long before a server does.

Two places in your tests call the seed, and the compiler will point at them: `DatabaseTests` has a test that seeds a second time to check nothing is duplicated. It now passes the owner's string: `await seeder.SeedDevelopmentDataAsync(factory.OwnerConnectionString, CancellationToken.None);`.

`InDatabaseContainerAsync` is for the backup test below: it runs a shell command inside the database container, as `yasda_owner`, like the backup service does.

### Prove it: the app can use its tables and cannot change them

(The test below needs `using Dapper;` at the top of `OperationsTests.cs`, for `ExecuteAsync`.)

Two tests. The first is the lesson's promise. Every statement that would change the structure is refused by the database, whatever our code does:

```csharp
// tests/Yasda.Integration.Tests/OperationsTests.cs (added)
    // The app's own login can change rows, never the schema: a compromised app can't drop a table.
    [Theory]
    [InlineData("CREATE TABLE identity.intruder (id int)")]
    [InlineData("DROP TABLE identity.sign_in_attempt")]
    [InlineData("ALTER TABLE identity.sign_in_attempt ADD COLUMN intruder int")]
    public async Task The_app_role_cannot_change_the_schema(string ddl)
    {
        await using var conn = factory.OpenDatabase();
        var act = () => conn.ExecuteAsync(ddl);
        (await act.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().BeOneOf("42501", "42P01");
    }
```

`factory.OpenDatabase()` connects as `yasda_app` (the same login the app uses). SQLSTATE `42501` is *insufficient privilege*; `42P01` is *no such table*, which a role without access to a table may also receive. **Make it fail once.** In `create-roles.sql`, delete the line `ALTER DEFAULT PRIVILEGES FOR ROLE yasda_owner GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO yasda_app;`. This time it is not this test that fails: it is *every other test that touches a table*, because a table the owner builds is no longer usable by the app. That is the line that makes the two-login design *work*; the `REVOKE`s make it *safe*. Put it back.

The second is the backup's proof, and we come back to it in step 7.

## 3. Migrations as a step: bundles

Until now the app ran its own migrations on start in development. In production, `yasda_app` cannot, and should not: a migration is a change to the structure, and it should happen on purpose, once, before the new code starts.

EF Core can package a module's migrations into a single executable, a **migration bundle**. Give it a connection string, and it applies every migration that database has not had yet. Running it twice is harmless. We make one for each module, because each module has its own DbContext and its own migration history (lesson 13's islands again):

```bash
dotnet ef migrations bundle --project src/Modules/Tickets/Yasda.Modules.Tickets --startup-project src/Modules/Tickets/Yasda.Modules.Tickets --output migrate-Tickets --force
./migrate-Tickets --connection "Host=localhost;Database=yasda;Username=yasda_owner;Password=...;"
```

You will not run that by hand on a server. The `migrate` container does it for all four, in the order the modules were registered:

```bash
# deploy/compose/migrate.sh
#!/bin/sh
# Brings every module's schema up to date, as yasda_owner, then exits. Safe to run on every deploy: each bundle
# applies only the migrations that database hasn't had yet.
set -e
for module in Identity Tickets Sla Knowledge; do
    echo "== $module"
    "/migrations/migrate-$module" --connection "$YASDA_OWNER_CONNECTION"
done
echo "All schemas are up to date."
```

`set -e` stops the script at the first failure, so `migrate` exits with an error and Compose never starts the app on a half-migrated database. The connection is `yasda_owner`'s, passed in as `YASDA_OWNER_CONNECTION`.

## 4. The Dockerfile: two images from one build

A **multi-stage** Dockerfile builds in one environment and ships from a smaller one. One file, three stages, two finished images:

```dockerfile
# Dockerfile
# syntax=docker/dockerfile:1
# Two images from one build: `app` (YASDA itself) and `migrate` (one-shot schema update, run before each app start).
# Both start from the same ASP.NET runtime image, so a server stores those layers once.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Restore first, from the project files only, so a code change doesn't re-download every package.
COPY Directory.Build.props Directory.Packages.props Yasda.slnx ./
COPY .config/ .config/
COPY src/Shared/Yasda.Shared.BuildingBlocks/*.csproj src/Shared/Yasda.Shared.BuildingBlocks/
COPY src/Shared/Yasda.Shared.Infrastructure/*.csproj src/Shared/Yasda.Shared.Infrastructure/
COPY src/Modules/Identity/Yasda.Modules.Identity/*.csproj src/Modules/Identity/Yasda.Modules.Identity/
COPY src/Modules/Identity/Yasda.Modules.Identity.Contracts/*.csproj src/Modules/Identity/Yasda.Modules.Identity.Contracts/
COPY src/Modules/Tickets/Yasda.Modules.Tickets/*.csproj src/Modules/Tickets/Yasda.Modules.Tickets/
COPY src/Modules/Tickets/Yasda.Modules.Tickets.Contracts/*.csproj src/Modules/Tickets/Yasda.Modules.Tickets.Contracts/
COPY src/Modules/Sla/Yasda.Modules.Sla/*.csproj src/Modules/Sla/Yasda.Modules.Sla/
COPY src/Modules/Sla/Yasda.Modules.Sla.Contracts/*.csproj src/Modules/Sla/Yasda.Modules.Sla.Contracts/
COPY src/Modules/Knowledge/Yasda.Modules.Knowledge/*.csproj src/Modules/Knowledge/Yasda.Modules.Knowledge/
COPY src/Yasda.Web/*.csproj src/Yasda.Web/
COPY src/Yasda.Api/*.csproj src/Yasda.Api/
RUN dotnet restore src/Yasda.Api && dotnet tool restore

COPY src/ src/
RUN dotnet publish src/Yasda.Api -c Release -o /out/app --no-restore

# One migration bundle per module (each has its own DbContext and history), built for this image's CPU.
RUN rid=linux-$([ "$TARGETARCH" = "arm64" ] && echo arm64 || echo x64) \
 && for m in Identity Tickets Sla Knowledge; do \
      dotnet ef migrations bundle --configuration Release -r "$rid" \
        --project "src/Modules/$m/Yasda.Modules.$m" --startup-project "src/Modules/$m/Yasda.Modules.$m" \
        --output "/out/migrations/migrate-$m" --force || exit 1; \
    done

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS migrate
WORKDIR /migrations
COPY --from=build /out/migrations/ ./
COPY deploy/compose/migrate.sh ./
USER $APP_UID
ENTRYPOINT ["/bin/sh", "/migrations/migrate.sh"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS app
WORKDIR /app
COPY --from=build /out/app/ ./
# Where ticket attachments are kept. The folder belongs to the app's user, so the volume Compose mounts here (which starts as a copy of
# it) is writable by the app and by nobody else.
RUN mkdir -p /var/lib/yasda/attachments && chown $APP_UID /var/lib/yasda/attachments
ENV Attachments__Directory=/var/lib/yasda/attachments
# Never root: the image's built-in unprivileged user.
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Yasda.Api.dll"]
```

One thing to check before you build. The Dockerfile copies the tool manifest from `.config/` (`COPY .config/ .config/`) and runs `dotnet tool restore`, because the bundles need `dotnet ef`. Lesson 05 made that manifest with `dotnet new tool-manifest`. Look at where yours is: `ls -a` in the solution folder. If you see `.config/dotnet-tools.json`, nothing to do. If you see `dotnet-tools.json` beside the solution file instead, move it where the Dockerfile and `dotnet tool restore` both expect it:

```bash
mkdir -p .config
git mv dotnet-tools.json .config/
```

One more file belongs beside the Dockerfile: `.dockerignore`. The build sends the whole folder to the builder, and `COPY src/ src/` would carry your local `bin` and `obj` folders along, with paths from your own machine inside them, which breaks the restore. This file lists what to leave out:

```text
# .dockerignore
# Only what the build needs: no build output, no tests, no local secrets.
**/bin/
**/obj/
**/.vs/
**/*.user
tests/
deploy/compose/secrets/
deploy/compose/backups/
deploy/compose/.env
release/
```

The last three lines matter beyond speed: they keep your certificate, your backups and your `.env` out of an image, where they would travel with it.

Now let's read the Dockerfile as the story of one build.

- **`build` stage.** Starts from the .NET SDK, which can compile. It copies *only the project files* first and runs `dotnet restore`, then copies the source. Why that order? A **layer** is a cached step. A package restore takes minutes. If we copied everything first, any change to any source file would throw away the cached restore. This way, the restore layer is reused until a project file or a package changes.
- **`dotnet publish`** produces the app: compiled, trimmed to what runs, with the browser app's files inside.
- **The bundles** are built in the same stage, one per module, for the CPU of the machine the image is built on (`TARGETARCH`: x64 or arm64). The `for` loop with `|| exit 1` makes the *build* fail if any bundle cannot be built, instead of shipping an image with a missing one.
- **`migrate` stage.** Starts from the much smaller ASP.NET *runtime* image (no compiler), copies only the bundles and `migrate.sh`, and runs as `$APP_UID`.
- **`app` stage.** Also from the runtime image, with the published app, and a folder for attachments that belongs to the app's user (`chown $APP_UID`).
- **`USER $APP_UID`** runs both as the image's built-in unprivileged user, never root. If something breaks out of the app, it is not root inside the container either.
- **`ASPNETCORE_HTTP_PORTS=8080`** makes the app listen on plain HTTP, on a high port, inside the private network. Caddy is the one that speaks HTTPS to the world.

Because both images start from the same runtime image, a server stores those layers once.

## 5. Compose: the whole deployment in one file

Here it is. We will read it service by service.

```yaml
# deploy/compose/compose.yaml
# All of YASDA on one container host. Settings and secrets come from .env next to this file (see .env.example).
#   podman compose up -d --build      first install, and every upgrade after it (docker compose works the same)
# The ",z" on each mounted file lets SELinux hosts (Fedora, RHEL) share it with the container; elsewhere it's ignored.
name: yasda

services:
  db:
    image: docker.io/library/postgres:18
    restart: unless-stopped
    environment:
      POSTGRES_PASSWORD: ${POSTGRES_PASSWORD:?Set POSTGRES_PASSWORD in .env}
      YASDA_OWNER_PASSWORD: ${YASDA_OWNER_PASSWORD:?Set YASDA_OWNER_PASSWORD in .env}
      YASDA_APP_PASSWORD: ${YASDA_APP_PASSWORD:?Set YASDA_APP_PASSWORD in .env}
      TZ: ${TZ:-Asia/Manila}
    volumes:
      - db-data:/var/lib/postgresql
      - ../postgres/create-roles.sql:/yasda/create-roles.sql:ro,z
      - ./initdb:/docker-entrypoint-initdb.d:ro,z
    healthcheck:
      test: ["CMD-SHELL", "pg_isready --username postgres --dbname yasda"]
      interval: 5s
      retries: 30
    # No ports: only the other containers reach the database.

  migrate:
    build: { context: ../.., target: migrate }
    environment:
      YASDA_OWNER_CONNECTION: Host=db;Database=yasda;Username=yasda_owner;Password=${YASDA_OWNER_PASSWORD};GSS Encryption Mode=Disable
    depends_on:
      db: { condition: service_healthy }
    restart: "no"

  api:
    build: { context: ../.., target: app }
    restart: unless-stopped
    depends_on:
      migrate: { condition: service_completed_successfully }
    environment:
      ConnectionStrings__YasdaDb: Host=db;Database=yasda;Username=yasda_app;Password=${YASDA_APP_PASSWORD};GSS Encryption Mode=Disable
      # Caddy is the only way in, so the app may trust its X-Forwarded-For and X-Forwarded-Proto headers.
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: "true"
      # Virus scanning is off unless CLAMAV_HOST is set (see the clamav service below).
      ClamAv__Host: ${CLAMAV_HOST:-}
      DataProtection__CertificatePath: /run/secrets/dataprotection.pfx
      DataProtection__CertificatePassword: ${DATAPROTECTION_CERTIFICATE_PASSWORD:?Set DATAPROTECTION_CERTIFICATE_PASSWORD in .env}
      InitialAdmin__Email: ${INITIAL_ADMIN_EMAIL:-}
      InitialAdmin__Password: ${INITIAL_ADMIN_PASSWORD:-}
      App__PublicUrl: ${APP_PUBLIC_URL:?Set APP_PUBLIC_URL in .env}
      Smtp__Host: ${SMTP_HOST:-}
      Smtp__Port: ${SMTP_PORT:-587}
      Smtp__Username: ${SMTP_USERNAME:-}
      Smtp__Password: ${SMTP_PASSWORD:-}
      Smtp__From: ${SMTP_FROM:-}
      OTEL_EXPORTER_OTLP_ENDPOINT: ${OTEL_EXPORTER_OTLP_ENDPOINT:-}
      TZ: ${TZ:-Asia/Manila}
    volumes:
      - ./secrets/dataprotection.pfx:/run/secrets/dataprotection.pfx:ro,z
      - attachments:/var/lib/yasda/attachments

  # Optional virus scanner for attachments: start everything with `--profile clamav` and set CLAMAV_HOST=clamav in .env. Without it the
  # app accepts files after its own checks (size, type) only. With it, a file is scanned before it is stored, and an upload is refused
  # whenever the scanner can't be reached. ClamAV is GPL-licensed software that runs here as its own container; YASDA only talks to it over the network.
  clamav:
    image: docker.io/clamav/clamav:stable
    profiles: ["clamav"]
    restart: unless-stopped
    volumes:
      - clamav-data:/var/lib/clamav

  caddy:
    image: docker.io/library/caddy:2
    restart: unless-stopped
    depends_on: [api]
    ports:
      - "80:80"
      - "443:443"
      - "443:443/udp"
    environment:
      YASDA_DOMAIN: ${YASDA_DOMAIN:?Set YASDA_DOMAIN in .env}
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro,z
      - caddy-data:/data
      - caddy-config:/config

  backup:
    image: docker.io/library/postgres:18
    restart: unless-stopped
    depends_on:
      db: { condition: service_healthy }
    environment:
      PGPASSWORD: ${YASDA_OWNER_PASSWORD}
      BACKUP_TIME: ${BACKUP_TIME:-01:00}
      KEEP_DAILY: ${BACKUP_KEEP_DAILY:-7}
      KEEP_WEEKLY: ${BACKUP_KEEP_WEEKLY:-4}
      TZ: ${TZ:-Asia/Manila}
    volumes:
      - ./backup.sh:/backup.sh:ro,z
      - attachments:/attachments:ro
      - ${BACKUP_DIR:-./backups}:/backups:z
    entrypoint: ["/bin/sh", "/backup.sh"]

volumes:
  db-data:
  attachments:
  clamav-data:
  caddy-data:
  caddy-config:
```

**`db`.** The official PostgreSQL 18 image, by its full name (`docker.io/library/postgres:18`), because Podman refuses to guess which registry a short name means when there is no terminal. Its data is a named **volume** (`db-data`), storage that outlives the container. Two files are mounted read-only: `create-roles.sql`, and a small script in `initdb/` that PostgreSQL's image runs *once*, the first time the volume is empty, which runs the roles script with the passwords from the environment. The `healthcheck` runs `pg_isready` every five seconds: other services wait for it. No `ports:` line, so only the other containers can reach the database; the internet cannot.

**`migrate`.** Built from the `migrate` stage. `depends_on: db: condition: service_healthy` waits until the database answers. `restart: "no"` because it is meant to run once and exit.

**`api`.** Built from the `app` stage. `depends_on: migrate: condition: service_completed_successfully` means the app starts only after the migrations *succeeded*. Its settings are environment variables, which ASP.NET Core reads as configuration: a double underscore `__` is the colon of `appsettings.json`, so `ConnectionStrings__YasdaDb` is `ConnectionStrings:YasdaDb`. It connects as `yasda_app`. `ASPNETCORE_FORWARDEDHEADERS_ENABLED` is the setting lesson 32 told you about: Caddy is the only thing that can reach the app, so it may trust Caddy's `X-Forwarded-For` and `X-Forwarded-Proto`. `DataProtection__CertificatePath` points at the certificate file mounted as a volume. `App__PublicUrl` is the address people reach YASDA at (lesson 19), and the `:?` makes Compose refuse to start if it is missing.

That `${NAME:?message}` form is a safeguard worth knowing. `${NAME:-default}` uses a default when the variable is empty. `${NAME:?message}` stops with the message instead. For anything that *must* be set (a password, the public address), refusing to start beats guessing.

**`caddy`.** The reverse proxy, with its certificates in a volume so they survive restarts. `ports` publishes 80 and 443 (and 443/udp for HTTP/3) to the host. Its whole configuration is four lines:

```text
# deploy/compose/Caddyfile
# HTTPS for YASDA_DOMAIN, with a certificate Caddy obtains and renews by itself (Let's Encrypt). With
# YASDA_DOMAIN=localhost it uses its own local certificate instead, for trying the stack on one machine.
{$YASDA_DOMAIN} {
    encode zstd gzip
    reverse_proxy api:8080
}
```

`{$YASDA_DOMAIN}` is read from the environment. Give it a real domain name that points at this server, and Caddy gets a certificate from Let's Encrypt, renews it before it expires, and redirects HTTP to HTTPS, with no further setting. Give it `localhost`, and it makes its own local certificate (your browser will warn: that is expected, and only for trying things out). `encode zstd gzip` compresses answers. `reverse_proxy api:8080` forwards everything to the app, by the service's name: inside a Compose network, a service name is a host name.

**`backup`.** A PostgreSQL image again, because it has `pg_dump`. We come to it in step 7.

**`clamav`.** Optional. We come to it in step 8.

**`volumes`.** Named volumes for the database, the attachments, ClamAV's signatures and Caddy's data. Named volumes are managed by Podman, so a `podman compose down` does not delete them. `podman compose down -v` does, so be careful with `-v`.

A note on the strange `,z` at the end of some mounts. It is for hosts with **SELinux** (Fedora, RHEL), a security layer that stops a container reading a host file unless the file is labeled for it. `:ro,z` means read-only and "relabel this file so the container may read it". On a host without SELinux the `z` is ignored. A missing `,z` on Fedora is the cause of a "permission denied" that `ls -l` swears is wrong.

## 6. Secrets, and the first start

Two kinds of secret live outside the repository: passwords in `.env`, and the data-protection certificate.

Start with `.env`. The file `.env.example` lists every setting, with what it is for:

```bash
# deploy/compose/.env.example
# Copy to .env (same folder), fill in, and keep it private: chmod 600 .env. Never commit .env.
# Make each password with:  openssl rand -hex 24

# The address people type. With a real domain pointing at this server, Caddy gets an HTTPS certificate by itself.
# Use localhost to try everything on one machine.
YASDA_DOMAIN=helpdesk.example.ph

POSTGRES_PASSWORD=
YASDA_OWNER_PASSWORD=
YASDA_APP_PASSWORD=

# The certificate that encrypts sign-in keys at rest: secrets/dataprotection.pfx, and its password.
DATAPROTECTION_CERTIFICATE_PASSWORD=

# First install only: the first administrator. Remove both after they have signed in and changed the password.
INITIAL_ADMIN_EMAIL=
INITIAL_ADMIN_PASSWORD=

# The address people reach YASDA at, without a trailing slash. The links in notification emails start with it.
APP_PUBLIC_URL=https://yasda.example.com

# For notification and "forgot password" emails. Without a host, those emails go to the app's log instead.
SMTP_HOST=
SMTP_PORT=587
SMTP_USERNAME=
SMTP_PASSWORD=
SMTP_FROM=

# Optional virus scanning of attachments: set to clamav and start with `podman compose --profile clamav up -d`.
CLAMAV_HOST=

# Optional: where logs, traces and metrics go (an OTLP endpoint).
OTEL_EXPORTER_OTLP_ENDPOINT=

TZ=Asia/Manila
BACKUP_TIME=01:00
# Nightly backups keep the last 7 days, and the Sunday backup of the last 4 weeks.
BACKUP_KEEP_DAILY=7
BACKUP_KEEP_WEEKLY=4
BACKUP_DIR=./backups
```

Copy it and fill it in:

```bash
cd course-validation/business/deploy/compose
cp .env.example .env
chmod 600 .env
```

`chmod 600` means only the file's owner may read it. Make each password with `openssl rand -hex 24`, which prints 48 random hexadecimal characters:

```bash
openssl rand -hex 24
```

You need one each for `POSTGRES_PASSWORD`, `YASDA_OWNER_PASSWORD`, `YASDA_APP_PASSWORD` and `DATAPROTECTION_CERTIFICATE_PASSWORD`, and a longer-than-ten-characters password for `INITIAL_ADMIN_PASSWORD`. The settings the compose file marks with `:?` are the ones it will not start without. `YASDA_DOMAIN` is `localhost` to try everything on one machine.

Now the certificate that encrypts the sign-in keys (lesson 32). `openssl` makes a self-signed one, and packs it with its private key into the `.pfx` file the app loads:

```bash
openssl req -x509 -newkey rsa:2048 -nodes -keyout key.pem -out cert.pem -days 3650 -subj "/CN=yasda-dataprotection"
openssl pkcs12 -export -inkey key.pem -in cert.pem -out secrets/dataprotection.pfx -passout "pass:THE-PASSWORD-FROM-ENV"
rm key.pem cert.pem
chmod 644 secrets/dataprotection.pfx
```

The password after `pass:` must be the same as `DATAPROTECTION_CERTIFICATE_PASSWORD` in `.env`. A self-signed certificate is fine here: nobody's browser ever sees it. It is only the key that locks the key table. The folder `secrets/` has a `.gitignore` that ignores everything but itself.

Why `chmod 644`, readable by everyone, for a private key? Because the app runs inside the container as user number 1654, not as you, and a file only you can read is a file the container cannot. The file is protected by its password, and the folder by your server's own permissions. If that bothers you, the alternative is to give the file to the container's user: `podman unshare chown 1654:1654 secrets/dataprotection.pfx`, and keep it `600`.

Then start everything:

```bash
podman compose up -d --build
```

`-d` runs in the background; `--build` builds the two images. The first time takes several minutes. Watch the migrations:

```bash
podman compose logs migrate
```

You should see a line for each module (`== Identity`, `== Tickets`, `== Sla`, `== Knowledge`) with the bundle applying its migrations, and finally `All schemas are up to date.` Then check that the app is healthy through Caddy:

```bash
curl -k https://localhost/health/ready
```

`-k` accepts Caddy's local certificate. The answer is `Healthy`. Open `https://localhost`, sign in with `INITIAL_ADMIN_EMAIL` and its password, and you are in YASDA, on your server, as the Admin.

Lesson 16's **first administrator** is what made that possible: `InitialAdmin__Email` and `InitialAdmin__Password` create the first Admin only when the database has no users. Now **remove both from `.env`**, and run `podman compose up -d` again. A password you typed once into a file should not live there. The app logs a warning if the settings are still there after users exist.

## 7. Backups, and a restore you have actually tried

Two things hold your data: the database, and the folder of attachments. A backup has to have both, and they have to agree.

The `backup` service runs this script. It sleeps until `BACKUP_TIME` (01:00 by default), writes both files, prunes old ones, and sleeps again:

```bash
# deploy/compose/backup.sh
#!/bin/sh
# Every night at BACKUP_TIME (local, from TZ), two files in /backups: the database (yasda-DATE.dump) and the ticket attachments
# (yasda-DATE-attachments.tar.gz). The database is dumped first: every attachment a dumped row points to is then in the archive made a
# moment later (a file added in between only has no row in the dump, which does no harm).
# It keeps the last KEEP_DAILY days, and the Sunday backups of the last KEEP_WEEKLY weeks.
# /backups is a folder on the host. Copy it off this machine too: a backup that dies with the server is no backup.
set -e

keep_daily=${KEEP_DAILY:-7}
keep_weekly=${KEEP_WEEKLY:-4}

backup_once() {
    day=$(date +%F)
    dump="/backups/yasda-$day.dump"
    files="/backups/yasda-$day-attachments.tar.gz"

    if pg_dump --host db --username yasda_owner --dbname yasda --format=custom --file "$dump.partial"; then
        mv "$dump.partial" "$dump"
    else
        rm -f "$dump.partial"
        echo "$(date) BACKUP FAILED: the database could not be dumped" >&2
        return
    fi

    if tar -czf "$files.partial" -C /attachments .; then
        mv "$files.partial" "$files"
        echo "$(date) backup written: $dump and $files"
    else
        rm -f "$files.partial"
        echo "$(date) BACKUP FAILED: the attachments could not be archived" >&2
    fi
}

# Removes the backups that are neither recent nor from a Sunday of the last weeks.
remove_old() {
    now=$(date +%s)
    for dump in /backups/yasda-*.dump; do
        [ -e "$dump" ] || continue
        day=$(basename "$dump" .dump | sed 's/^yasda-//')
        age=$(( (now - $(date -d "$day" +%s)) / 86400 ))
        weekday=$(date -d "$day" +%u)   # 7 is Sunday

        keep=no
        [ "$age" -le "$keep_daily" ] && keep=yes
        [ "$weekday" = 7 ] && [ "$age" -le $((keep_weekly * 7)) ] && keep=yes
        if [ "$keep" = no ]; then
            rm -f "$dump" "/backups/yasda-$day-attachments.tar.gz"
        fi
    done
}

while true; do
    target=$(date -d "today ${BACKUP_TIME:-01:00}" +%s)
    [ "$target" -le "$(date +%s)" ] && target=$(date -d "tomorrow ${BACKUP_TIME:-01:00}" +%s)
    sleep $((target - $(date +%s)))

    backup_once
    remove_old
done
```

Read it for the three decisions in it.

- **The database first, then the files.** Rows point to files. If we archive the files first and a ticket with a new attachment arrives in between, the dump would have a row pointing at a file the archive does not have. In this order, the worst case is a file in the archive that no row in the dump points to, which is harmless waste.
- **`.partial` names.** Each file is written under a `.partial` name and renamed when it is complete. A crash in the middle of a dump leaves a `.partial` file that cleanup ignores, not a half-written file that looks like a backup.
- **Seven daily and four Sunday backups.** `remove_old` keeps anything from the last `KEEP_DAILY` days, and any Sunday's from the last `KEEP_WEEKLY` weeks. That is a week of fine-grained history, and a month of coarse history, in about eleven files.

Put the folder `backups/` (or wherever `BACKUP_DIR` points) on a schedule that copies it **off this machine**. A copy to another server, or to a cloud bucket, is yours to arrange: it depends on what you have.

To try the backup without waiting for the night, set `BACKUP_TIME` in `.env` to a minute or two from now (in the server's time zone, for example `14:35`), then restart just that service:

```bash
podman compose up -d backup
```

When the time comes, `backups/` holds two files: `yasda-DATE.dump` and `yasda-DATE-attachments.tar.gz`. Do not trust it yet.

### The restore

Here is the other half: the script that puts a backup back.

```bash
# deploy/compose/restore.sh
#!/bin/sh
# Puts a backup back. Run it on the server, in this folder:
#   ./restore.sh backups/yasda-2026-11-28.dump
# It stops the app, replaces the database with the dump, and (if the matching yasda-DATE-attachments.tar.gz is beside it) replaces the
# attachments with the archive. Then it starts the app again. Everything saved after the backup was made is lost: that is what a
# restore means. Use `docker compose` instead of `podman compose` if that is what this server runs.
set -e

dump=$1
if [ -z "$dump" ] || [ ! -f "$dump" ]; then
    echo "Usage: ./restore.sh backups/yasda-DATE.dump" >&2
    exit 1
fi
files="${dump%.dump}-attachments.tar.gz"

echo "Stopping the app..."
podman compose stop caddy api

echo "Restoring the database from $dump..."
podman compose exec -T db pg_restore --username yasda_owner --dbname yasda --clean --if-exists --no-owner < "$dump"

if [ -f "$files" ]; then
    echo "Restoring the attachments from $files..."
    podman compose run --rm --no-deps -T -v "$(pwd)/$files:/restore/attachments.tar.gz:ro,z" --entrypoint sh api \
        -c 'rm -rf /var/lib/yasda/attachments/* && tar -xzf /restore/attachments.tar.gz -C /var/lib/yasda/attachments'
else
    echo "No attachments archive beside the dump ($files): the attachments are left as they are." >&2
fi

echo "Starting the app..."
podman compose start api caddy
echo "Done. Sign in and check a ticket with a file on it."
```

Run it from the same folder, with the dump:

```bash
./restore.sh backups/yasda-2026-11-28.dump
```

It stops the app and Caddy, replaces the database with the dump (`--clean --if-exists` drops what is there first, `--no-owner` makes `yasda_owner` the owner whatever the dump says), and, if the matching attachments archive sits beside it, empties the attachments folder and unpacks the archive. Then it starts the app. **Everything saved after the backup was made is lost.** That is what restoring means.

A restore is something you do on the worst day of your year. So try it today. On your trial server, create a ticket, run the backup, create a second ticket, run `restore.sh`, and look: the first ticket is there, the second is gone, and the attachments are back. The first time you restore must not be an emergency.

The commands themselves, `pg_dump` and `pg_restore`, are run by a test, so a change that makes a dump un-restorable is caught on every build. It files a ticket through the real API, dumps the real database, creates an empty database as a rebuilt server would, restores into it, and checks that the ticket, its message and the search functions came back:

```csharp
// tests/Yasda.Integration.Tests/BackupRestoreTests.cs (new)
using System.Net.Http.Json;
using AwesomeAssertions;

namespace Yasda.Integration.Tests;

// A backup nobody has restored is only a hope. These run the same pg_dump and pg_restore commands as deploy/compose/backup.sh and
// restore.sh, against the real schemas, and restore into a brand-new database like a rebuilt server would: nothing in it but what the backup
// brings back, including the unaccent extension and the search indexes.
[Collection("Integration")]
public class BackupRestoreTests(CustomWebAppFactory factory)
{
    private sealed record Created(long Id);

    [Fact]
    public async Task A_dump_restored_into_an_empty_database_brings_back_the_tickets_and_the_search_works()
    {
        var requester = await factory.ClientFor("requester@yasda.local");
        var subject = $"Backup me {Guid.NewGuid():N}";
        var response = await requester.PostAsJsonAsync("/api/tickets", new { subject, message = "Details that must survive." });
        var id = (await response.Content.ReadFromJsonAsync<Created>())!.Id;
        await Waiting.OutboxesAreDrainedAsync(factory.OpenDatabase());

        var dump = await factory.InDatabaseContainerAsync("pg_dump --host localhost --username yasda_owner --dbname yasda_test --format=custom --file /tmp/restore-test.dump");
        dump.ExitCode.Should().Be(0, dump.Output);

        var created = await factory.InDatabaseContainerAsync("psql --host localhost --username postgres -c 'CREATE DATABASE yasda_restored OWNER yasda_owner' 2>&1 || true");
        var restore = await factory.InDatabaseContainerAsync("pg_restore --host localhost --username yasda_owner --dbname yasda_restored --clean --if-exists --no-owner /tmp/restore-test.dump");
        restore.ExitCode.Should().Be(0, created.Output + restore.Output);

        var ticket = await factory.InDatabaseContainerAsync($"psql --host localhost --username yasda_owner --dbname yasda_restored --tuples-only --no-align -c \"SELECT subject FROM tickets.ticket WHERE id = {id}\"");
        var message = await factory.InDatabaseContainerAsync($"psql --host localhost --username yasda_owner --dbname yasda_restored --tuples-only --no-align -c \"SELECT body FROM tickets.ticket_message WHERE ticket_id = {id}\"");
        var search = await factory.InDatabaseContainerAsync($"psql --host localhost --username yasda_owner --dbname yasda_restored --tuples-only --no-align -c \"SELECT COUNT(*) FROM tickets.search_tickets(NULL, NULL, NULL, NULL, false, 'Backup', 'backup:*', true, NULL, false, 'id', true, 1, 20)\"");
        ticket.Output.Trim().Should().Be(subject);
        message.Output.Trim().Should().Be("Details that must survive.");
        long.Parse(search.Output.Trim(), System.Globalization.CultureInfo.InvariantCulture).Should().BeGreaterThan(0, "the search functions, the unaccent extension and the indexes come back with the data");
    }
}
```

The last assertion is the one that earns its keep: the search functions, the `unaccent` extension and the indexes of lesson 29 come back with the data. **Make it fail once.** In the restore command, change `--no-owner` to `--no-owner --section=pre-data`. The restore then brings back only the structure, not the rows, and the first assertion fails: the ticket is not there. Put it back.

## 8. Virus scanning, if you want it

Lesson 28's scanner is off by default. Compose has a profile for it: a **profile** is a service that starts only when you ask. In `.env`, set `CLAMAV_HOST=clamav`, then:

```bash
podman compose --profile clamav up -d
```

The first start downloads ClamAV's database of signatures, which takes a few minutes, and until it has finished the scanner does not answer, so uploads are refused with `TICKETS-0026` ("Files can't be checked right now"). That is the behavior lesson 28 designed: no answer means no.

To see it catch something, use the **EICAR test file**: a harmless text string that every virus scanner agrees to treat as a virus, made for exactly this. Save this one line as `eicar.txt`:

```
X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*
```

Attach it to a ticket. It is refused with `TICKETS-0025`, "The file was refused by the virus scanner". ClamAV is licensed under the GPL, and it runs here as its own container, which YASDA only talks to over the network, so nothing about it touches YASDA's MIT license (lesson 28).

## Mistakes to avoid

- Running the app as the database owner. Then a hole in the app is a hole in every table.
- Letting the app migrate itself in production. A migration is a step you take, once, on purpose.
- Putting a secret in a file that is committed. `.env` and `secrets/*.pfx` are both ignored; check that they still are.
- A certificate the container cannot read. The app runs as user 1654, not you. Either `chmod 644` it, or `podman unshare chown 1654:1654` it.
- Forgetting `,z` on Fedora. A bind-mounted file is invisible to the container until SELinux is told it may be shared.
- Short image names (`postgres:18`). Podman will not guess the registry without a terminal. Write `docker.io/library/postgres:18`.
- Publishing the database's port. No `ports:` on `db` is the point: only the other containers reach it.
- `podman compose down -v`. The `-v` deletes your volumes: the database and the attachments. Use `down` without it.
- Leaving `InitialAdmin` in `.env` after the first sign-in.
- Backups only on the server. Copy them off it, and *restore one* before you need to.
- Testing as a superuser. A test database where every login can do everything hides every permission mistake until the server.

## Let's run it!

```bash
dotnet test --solution Yasda.slnx
```

The new test class takes about a minute, because it starts a PostgreSQL server of its own. Then, from `deploy/compose`, with `.env` filled in and `secrets/dataprotection.pfx` made:

```bash
podman compose up -d --build
podman compose logs migrate
curl -k https://localhost/health/ready
```

You should see `All schemas are up to date.` in the log, and `Healthy` from the health check. Sign in at `https://localhost` as the initial admin, file a ticket, attach a file, and set `BACKUP_TIME` a minute or two ahead so you see both backup files appear in `backups/`. Then break something on purpose: delete the ticket's file from the attachments volume, run `./restore.sh` with the backup, and watch the ticket and its file come back.

## Let's check!

1. Why does the app connect as `yasda_app` and not as the owner, and what can `yasda_app` *not* do?
2. What does `ALTER DEFAULT PRIVILEGES FOR ROLE yasda_owner` do, and why does a migration next month not need a new `GRANT`?
3. Why are migrations a separate container that runs before the app, and not something the app does on start?
4. Why does the Dockerfile copy the project files and restore before it copies the source?
5. What are the two images the Dockerfile makes, and what is in each?
6. What does `condition: service_completed_successfully` guarantee for `api`?
7. What does `${NAME:?message}` do that `${NAME:-default}` does not, and where do we use it?
8. Why has the database no `ports:` line?
9. Why is `ASPNETCORE_FORWARDEDHEADERS_ENABLED` set only in the Compose file, and not in the code?
10. Why must the certificate file be readable by user 1654, and what are the two ways to arrange it?
11. Why does the backup dump the database before it archives the attachments?
12. Why are backup files written as `.partial` first and renamed when they are complete?
13. Why should you restore a backup *before* you need to, and what does `restore.sh` lose?
14. What does a Compose profile do, and what happens to an upload while ClamAV is still downloading its signatures?
15. Why do the integration tests run as `yasda_app` and only the migration and seed step as `yasda_owner`?
16. What does `IModuleDatabase.MigrateAsync` take now, and why a connection string and not the app's `DbContext`?

And that's where this lesson ends. YASDA now lives on a server: one command builds it, migrations run before the app and only with the owner's login, the app can use its tables and nothing more, a reverse proxy looks after HTTPS, the sign-in keys are locked, and every night the data is copied out, with a way back that you have tried. Next time, we stand back and ask what "done" means: a checklist for a new installation's first day, and an honest list of what is not built. Good luck, developer!

---

← [Lesson 32 — Security and privacy: closing the doors we left open](32-security.md) · Next: [Lesson 34 — The production checklist: what "done" means](34-checklist.md) →
