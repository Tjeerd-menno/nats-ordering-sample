using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Shop.Persistence;

public static class DatabaseExtensions
{
    /// <summary>
    /// Registers the context for the Aspire connection name with health check, tracing and retries, applies
    /// its migrations before later hosted services start, and runs its outbox publisher. Because retries are
    /// on, explicit transactions must run inside Database.CreateExecutionStrategy().
    /// </summary>
    public static IHostApplicationBuilder AddShopDatabase<TContext>(this IHostApplicationBuilder builder, string connectionName)
        where TContext : DbContext
    {
        builder.AddNpgsqlDbContext<TContext>(connectionName);
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddHostedService<MigrationService<TContext>>();
        builder.Services.AddSingleton<OutboxPublisher<TContext>>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<OutboxPublisher<TContext>>());
        return builder;
    }
}

internal sealed class MigrationService<TContext>(IServiceScopeFactory scopes) : IHostedService where TContext : DbContext
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TContext>().Database.MigrateAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
