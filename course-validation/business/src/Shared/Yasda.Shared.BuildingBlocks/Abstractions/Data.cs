using System.Data;
using System.Data.Common;
using System.Reflection;

namespace Yasda.Shared.BuildingBlocks;

// A new connection per Dapper read; the caller disposes it.
public interface IDbConnectionFactory
{
    DbConnection Create();
}

// Migrations and seeding take the schema owner's connection string, not the app's: the app's own login can change rows, never the schema.
public interface IModuleDatabase
{
    string Module { get; }
    string Schema { get; }
    Task MigrateAsync(string ownerConnectionString, CancellationToken ct);
    Task SeedDevelopmentDataAsync(string ownerConnectionString, CancellationToken ct);
}

public static class EmbeddedSql
{
    public static string Read(Assembly assembly, string fileName)
    {
        var name = assembly.GetManifestResourceNames()
            .SingleOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Embedded SQL '{fileName}' not found in {assembly.GetName().Name}.");
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // Not EF's ExecuteSqlRaw: that treats { and } as placeholders and breaks on any brace in the script.
    public static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        var wasOpen = connection.State == ConnectionState.Open;
        if (!wasOpen) await connection.OpenAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            if (!wasOpen) await connection.CloseAsync();
        }
    }
}
