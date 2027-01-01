using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.KeyValueStore;
using NATS.Client.ObjectStore;
using NATS.Client.ObjectStore.Models;
using NATS.Net;
using Shop.Contracts;

namespace Shop.ServiceDefaults;

public static class MessagingExtensions
{
    /// <summary>
    /// Registers a shared NATS connection with JSON serialization, plus JetStream, KV and object store
    /// contexts. Reads Nats:Url, Nats:Username and Nats:Password. Streams and buckets are created before
    /// any hosted service registered after this call starts.
    /// </summary>
    public static TBuilder AddShopMessaging<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        IConfigurationSection settings = builder.Configuration.GetSection("Nats");
        var options = new NatsOpts
        {
            Url = settings["Url"] ?? "nats://localhost:4222",
            Name = builder.Environment.ApplicationName,
            SerializerRegistry = NatsClientDefaultSerializerRegistry.Default,
            AuthOpts = new NatsAuthOpts { Username = settings["Username"], Password = settings["Password"] },
        };
        builder.Services.AddSingleton(provider =>
            new NatsConnection(options with { LoggerFactory = provider.GetRequiredService<ILoggerFactory>() }));
        builder.Services.AddSingleton<INatsConnection>(provider => provider.GetRequiredService<NatsConnection>());
        builder.Services.AddSingleton<INatsJSContext>(provider => new NatsJSContext(provider.GetRequiredService<NatsConnection>()));
        builder.Services.AddSingleton<INatsKVContext>(provider => new NatsKVContext(provider.GetRequiredService<INatsJSContext>()));
        builder.Services.AddSingleton<INatsObjContext>(provider => new NatsObjContext(provider.GetRequiredService<INatsJSContext>()));
        builder.Services.AddHostedService<TopologyInitializer>();
        builder.Services.AddHealthChecks().AddCheck<NatsHealthCheck>("nats");
        return builder;
    }
}

internal sealed class NatsHealthCheck(NatsConnection connection) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            TimeSpan rtt = await connection.PingAsync(cancellationToken);
            return HealthCheckResult.Healthy($"RTT {rtt.TotalMilliseconds:F1} ms");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("NATS is unreachable.", exception);
        }
    }
}

/// <summary>Idempotently creates the whole topology, so services can start in any order.</summary>
public sealed class TopologyInitializer(INatsJSContext jetStream, INatsKVContext keyValue, INatsObjContext objects) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await jetStream.CreateOrUpdateStreamAsync(Stream(Topology.Streams.Orders, Topology.Subjects.OrdersAll,
            "Order lifecycle events published by ordering"), cancellationToken);
        await jetStream.CreateOrUpdateStreamAsync(Stream(Topology.Streams.Fulfillment, Topology.Subjects.FulfillmentAll,
            "Warehouse progress events published by fulfillment"), cancellationToken);

        await jetStream.CreateOrUpdateConsumerAsync(Topology.Streams.Orders,
            Consumer(Topology.Consumers.FulfillmentOrders, "Turns orders into warehouse tasks"), cancellationToken);
        await jetStream.CreateOrUpdateConsumerAsync(Topology.Streams.Fulfillment,
            Consumer(Topology.Consumers.OrderingProgress, "Projects warehouse progress onto orders"), cancellationToken);

        foreach ((string bucket, string description) in new[]
        {
            (Topology.Buckets.Stock, "Stock per SKU"),
            (Topology.Buckets.Reservations, "Stock reservation per order"),
        })
        {
            await keyValue.CreateOrUpdateStoreAsync(new NatsKVConfig(bucket) { Description = description, History = 10 }, cancellationToken);
        }

        await objects.CreateObjectStoreAsync(new NatsObjConfig(Topology.Buckets.PackingSlips) { Description = "Packing slip per order" }, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static StreamConfig Stream(string name, string subject, string description) => new(name, [subject])
    {
        Description = description,
        MaxAge = TimeSpan.FromDays(30),
        DuplicateWindow = TimeSpan.FromMinutes(5),
    };

    private static ConsumerConfig Consumer(string name, string description) => new(name)
    {
        Description = description,
        AckPolicy = ConsumerConfigAckPolicy.Explicit,
        DeliverPolicy = ConsumerConfigDeliverPolicy.All,
        AckWait = TimeSpan.FromSeconds(30),
        // Unlimited: an order must survive any outage. Consumers terminate messages they can never process.
        MaxDeliver = -1,
    };
}
