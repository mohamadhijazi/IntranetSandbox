using Intranet.Application.Abstractions;
using Intranet.Data.Abstractions;
using Intranet.Data.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Intranet.Providers;

public static class DatabaseProviderServiceCollectionExtensions
{
    public static IServiceCollection AddDatabaseProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<DatabaseProviderOptions>(configuration.GetSection(DatabaseProviderOptions.SectionName));
        services.AddSingleton<PostgresDialect>();
        services.AddSingleton<SqlServerDialect>();
        services.AddSingleton<MySqlDialect>();
        services.AddSingleton<IDbDialectAdapter>(provider => provider.GetRequiredService<PostgresDialect>());
        services.AddSingleton<IDbDialectAdapter>(provider => provider.GetRequiredService<SqlServerDialect>());
        services.AddSingleton<IDbDialectAdapter>(provider => provider.GetRequiredService<MySqlDialect>());
        services.AddSingleton<IDbDialectAdapter, SqliteDialect>();
        services.AddSingleton<DatabaseConnectionFactory>();
        services.AddSingleton<IDbConnectionFactory>(provider => provider.GetRequiredService<DatabaseConnectionFactory>());
        services.AddScoped<IDbCredentialRotator>(provider => new DatabaseCredentialRotator(
            Intranet.Domain.Enums.DatabaseProvider.Postgres, provider.GetRequiredService<PostgresDialect>(),
            provider.GetRequiredService<ISecretProvider>(), provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseProviderOptions>>()));
        services.AddScoped<IDbCredentialRotator>(provider => new DatabaseCredentialRotator(
            Intranet.Domain.Enums.DatabaseProvider.SqlServer, provider.GetRequiredService<SqlServerDialect>(),
            provider.GetRequiredService<ISecretProvider>(), provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseProviderOptions>>()));
        services.AddScoped<IDbCredentialRotator>(provider => new DatabaseCredentialRotator(
            Intranet.Domain.Enums.DatabaseProvider.MySql, provider.GetRequiredService<MySqlDialect>(),
            provider.GetRequiredService<ISecretProvider>(), provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseProviderOptions>>()));
        return services;
    }

    public static IServiceCollection AddSqliteWriteGate(this IServiceCollection services, bool inProcess)
    {
        if (inProcess)
        {
            services.AddSingleton<ISqliteWriteGate, SqliteWriteGate>();
        }
        else
        {
            services.AddSingleton<ISqliteWriteGate, PassThroughSqliteWriteGate>();
        }

        return services;
    }
}
