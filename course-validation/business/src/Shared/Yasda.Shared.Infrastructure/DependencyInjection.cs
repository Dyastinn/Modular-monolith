using Yasda.Shared.BuildingBlocks;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Yasda.Shared.Infrastructure;

public static class DependencyInjection
{
    // The platform services every module codes against.
    public static IServiceCollection AddSharedInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var connectionString = config.GetConnectionString("YasdaDb")
            ?? throw new InvalidOperationException("ConnectionStrings:YasdaDb is not configured.");

        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<IDbConnectionFactory, PostgresConnectionFactory>();
        services.AddScoped<ISharedConnection, SharedPostgresConnection>();

        // PostgreSQL names columns in snake_case (order_number); our DTOs use PascalCase (OrderNumber).
        // This tells Dapper that the two are the same name, for every read query in every module.
        Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
        Dapper.SqlMapper.AddTypeHandler(new DateOnlyTypeHandler());
        Dapper.SqlMapper.AddTypeHandler(new TimeOnlyTypeHandler());
        Dapper.SqlMapper.AddTypeHandler(new StringArrayTypeHandler());

        // Every module's DbContext picks up the registered interceptors (see each module's AddXModule).
        services.AddSingleton<IInterceptor, OutboxInterceptor>();
        services.AddSingleton<OutboxBacklog>();
        services.AddHostedService<OutboxDispatcher>();
        services.AddScoped<IIntegrationEventPublisher, IntegrationEventPublisher>();

        services.AddSingleton(ErrorCatalog.From(typeof(CommonErrors)));

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddSingleton<CompanyZone>();
        services.AddSingleton<TimeProvider, CompanyTimeProvider>();
        return services;
    }
}
