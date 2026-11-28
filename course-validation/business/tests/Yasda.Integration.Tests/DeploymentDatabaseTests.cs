using AwesomeAssertions;
using Dapper;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Yasda.Integration.Tests;

// The deployment's database pieces, with no app in the way: the two roles from deploy/postgres/create-roles.sql, and the pg_dump and
// pg_restore commands that deploy/compose/backup.sh and restore.sh run. This class starts a server of its own, so what it creates is
// seen by no other test.
public sealed class DeploymentDatabaseTests : IAsyncLifetime
{
    private const string Database = "yasda_deploy", OwnerPassword = "owner-test-only", AppPassword = "app-test-only";

    private readonly PostgreSqlContainer _postgres = TestDatabase.Container()
        .WithResourceMapping(new FileInfo(Path.Combine(AppContext.BaseDirectory, "create-roles.sql")), "/yasda/")
        .Build();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        var roles = await _postgres.ExecAsync(["psql", "-U", "postgres", "-v", "ON_ERROR_STOP=1", "-v", $"db={Database}",
            "-v", $"owner_password={OwnerPassword}", "-v", $"app_password={AppPassword}", "-f", "/yasda/create-roles.sql"]);
        if (roles.ExitCode != 0) throw new InvalidOperationException($"create-roles.sql failed: {roles.Stderr}");
    }

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync();
    }

    private NpgsqlConnection Connect(string user, string password, string database = Database)
    {
        var builder = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
            { Database = database, Username = user, Password = password, Pooling = false };
        return new NpgsqlConnection(builder.ConnectionString);
    }

    // Runs a shell command inside the database container, as yasda_owner, like the backup service does.
    private async Task<(long? ExitCode, string Output)> InContainerAsync(string command)
    {
        var result = await _postgres.ExecAsync(["sh", "-c", $"export PGPASSWORD={OwnerPassword}; {command}"]);
        return (result.ExitCode, result.Stdout + result.Stderr);
    }

    [Fact]
    public async Task The_app_role_can_use_what_the_owner_built_but_cannot_change_it()
    {
        await using (var owner = Connect("yasda_owner", OwnerPassword))
        {
            await owner.ExecuteAsync("CREATE SCHEMA tickets");
            await owner.ExecuteAsync("CREATE TABLE tickets.ticket (id int PRIMARY KEY, subject text NOT NULL)");
            await owner.ExecuteAsync("CREATE FUNCTION tickets.count_tickets() RETURNS bigint LANGUAGE sql STABLE AS $$ SELECT COUNT(*) FROM tickets.ticket $$");
        }

        await using var app = Connect("yasda_app", AppPassword);
        await app.ExecuteAsync("INSERT INTO tickets.ticket (id, subject) VALUES (1, 'Printer won''t print')");
        await app.ExecuteAsync("UPDATE tickets.ticket SET subject = 'Printer is fixed' WHERE id = 1");
        (await app.ExecuteScalarAsync<long>("SELECT tickets.count_tickets()")).Should().Be(1);
        (await app.ExecuteScalarAsync<string>("SELECT subject FROM tickets.ticket WHERE id = 1")).Should().Be("Printer is fixed");
        await app.ExecuteAsync("DELETE FROM tickets.ticket WHERE id = 1");

        foreach (var ddl in new[]
        {
            "CREATE TABLE tickets.intruder (id int)",
            "ALTER TABLE tickets.ticket ADD COLUMN intruder int",
            "DROP TABLE tickets.ticket",
            "CREATE TABLE public.intruder (id int)",
            "CREATE SCHEMA intruder",
        })
        {
            var act = () => app.ExecuteAsync(ddl);
            (await act.Should().ThrowAsync<PostgresException>($"the app role must not run: {ddl}")).Which.SqlState.Should().Be("42501");
        }
    }

    [Fact]
    public async Task A_dump_restored_into_an_empty_database_brings_back_the_rows_and_the_functions()
    {
        await using (var owner = Connect("yasda_owner", OwnerPassword))
        {
            await owner.ExecuteAsync("CREATE SCHEMA tickets");
            await owner.ExecuteAsync("CREATE TABLE tickets.ticket (id int PRIMARY KEY, subject text NOT NULL)");
            await owner.ExecuteAsync("INSERT INTO tickets.ticket VALUES (1, 'Backup me'), (2, 'Peña can''t sign in')");
            await owner.ExecuteAsync("CREATE FUNCTION tickets.count_tickets() RETURNS bigint LANGUAGE sql STABLE AS $$ SELECT COUNT(*) FROM tickets.ticket $$");
        }

        var dump = await InContainerAsync($"pg_dump --host localhost --username yasda_owner --dbname {Database} --format=custom --file /tmp/deploy-test.dump");
        dump.ExitCode.Should().Be(0, dump.Output);

        // A rebuilt server starts with an empty database; only a superuser can create one.
        var created = await _postgres.ExecAsync(["psql", "-U", "postgres", "-c", "CREATE DATABASE yasda_restored OWNER yasda_owner"]);
        created.ExitCode.Should().Be(0, created.Stderr);
        var restore = await InContainerAsync("pg_restore --host localhost --username yasda_owner --dbname yasda_restored --clean --if-exists --no-owner /tmp/deploy-test.dump");
        restore.ExitCode.Should().Be(0, restore.Output);

        await using var restored = Connect("yasda_owner", OwnerPassword, "yasda_restored");
        (await restored.QueryAsync<string>("SELECT subject FROM tickets.ticket ORDER BY id")).Should().Equal("Backup me", "Peña can't sign in");
        (await restored.ExecuteScalarAsync<long>("SELECT tickets.count_tickets()")).Should().Be(2, "the functions come back with the data");
    }
}
