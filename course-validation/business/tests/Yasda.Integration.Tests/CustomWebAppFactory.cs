using System.Net.Http.Headers;
using System.Net.Http.Json;
using Yasda.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Yasda.Integration.Tests;

// The whole API in memory against a throwaway PostgreSQL in a container: every run starts from an empty server, with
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

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:YasdaDb", ConnectionString);
        builder.UseSetting("ConnectionStrings:YasdaDbMigrations", OwnerConnectionString);
        builder.UseSetting("RateLimiting:RequestsPerMinute", "100000");
        builder.UseSetting("RateLimiting:AuthRequestsPerMinute", "100000");
        builder.UseSetting("Attachments:Directory", AttachmentsDirectory);
        builder.UseSetting("Outbox:PollIntervalMs", "200");
        builder.UseSetting("Mail:PollIntervalMs", "200");
        builder.UseSetting("Mail:MaxAttempts", "3");
        // The SLA scheduler wakes once an hour here; the tests run its scanner themselves, when they want it.
        builder.UseSetting("Sla:SchedulerSeconds", "3600");
        builder.UseSetting("Tickets:AutomationMinutes", "60000");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMailer>();
            services.AddSingleton<IMailer, TestMailer>();
        });
    }

    public sealed record Tokens(string AccessToken, string RefreshToken);

    public static async Task<Tokens> LoginAsync(HttpClient client, string email, string password = Password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Tokens>())!;
    }

    public async Task<HttpClient> ClientFor(string email)
    {
        var client = CreateClient();
        var tokens = await LoginAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }

    // A throwaway staff member, for tests that lock, disable or sign out a user, or need a second person in a role.
    public async Task<string> CreateUserAsync(string role)
    {
        await using var scope = Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"user-{Guid.NewGuid():N}@yasda.local";
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, FullName = "Test User" };
        var created = await users.CreateAsync(user, Password);
        if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(user, role);
        return email;
    }

    // Starts the app first if no test has yet: the app is what migrates the database.
    public NpgsqlConnection OpenDatabase()
    {
        _ = Server;
        return new(ConnectionString);
    }
}

// Stands in for the SMTP server: sends nothing, and refuses any mail whose subject says "[fail-test]", so a test can watch what the
// mail sender does with a mail that can't be delivered.
internal sealed class TestMailer : IMailer
{
    public Task SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        if (subject.Contains("[fail-test]"))
            throw new InvalidOperationException("The test mail server refused this mail.");
        return Task.CompletedTask;
    }
}

public static class TestDatabase
{
    // Fully qualified, so Podman doesn't ask which registry "postgres" means. The version production runs.
    public const string Image = "docker.io/library/postgres:18";

    public static PostgreSqlBuilder Container() => new PostgreSqlBuilder(Image);
}
