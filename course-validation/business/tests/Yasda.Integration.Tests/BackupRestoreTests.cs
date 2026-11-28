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
