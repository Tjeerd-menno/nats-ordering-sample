using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client.JetStream;

namespace Shop.Persistence;

/// <summary>An event stored in the same transaction as the state change it announces.</summary>
public sealed class OutboxMessage
{
    public long Sequence { get; private set; }
    public required string MessageId { get; init; }
    public required string Subject { get; init; }
    public required string Payload { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? PublishedAt { get; set; }
}

public static class OutboxExtensions
{
    /// <summary>Call from OnModelCreating.</summary>
    public static ModelBuilder AddOutbox(this ModelBuilder model)
    {
        model.Entity<OutboxMessage>(outbox =>
        {
            outbox.ToTable("outbox_messages");
            outbox.HasKey(message => message.Sequence);
            outbox.Property(message => message.Sequence).UseIdentityAlwaysColumn();
            outbox.Property(message => message.MessageId).HasMaxLength(200);
            outbox.Property(message => message.Subject).HasMaxLength(200);
            outbox.Property(message => message.Payload).HasColumnType("jsonb");
            outbox.HasIndex(message => message.MessageId).IsUnique();
            outbox.HasIndex(message => message.Sequence).HasFilter("\"PublishedAt\" IS NULL").HasDatabaseName("ix_outbox_pending");
        });
        return model;
    }

    /// <summary>
    /// Queues an event; the caller's SaveChanges commits it together with the state change. Use
    /// "{event}-{orderId}" as <paramref name="messageId"/>: JetStream uses it to drop duplicates.
    /// </summary>
    public static void Enqueue<TEvent>(this DbContext db, string messageId, string subject, TEvent payload, DateTimeOffset now) =>
        db.Set<OutboxMessage>().Add(new OutboxMessage
        {
            MessageId = messageId,
            Subject = subject,
            // Same casing as the NATS client's default JSON serializer, which consumers use to read it.
            Payload = JsonSerializer.Serialize(payload),
            CreatedAt = now,
        });
}

/// <summary>Publishes committed events to JetStream in commit order, at least once.</summary>
public sealed partial class OutboxPublisher<TContext>(IServiceScopeFactory scopes, INatsJSContext jetStream, TimeProvider clock,
    ILogger<OutboxPublisher<TContext>> logger) : BackgroundService where TContext : DbContext
{
    private const int BatchSize = 50;
    private static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Backoff = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await PublishBatchAsync(stoppingToken) < BatchSize)
                {
                    await Task.Delay(Idle, clock, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogPublishFailed(exception);
                await Task.Delay(Backoff, clock, stoppingToken);
            }
        }
    }

    /// <summary>Returns how many events were published.</summary>
    public async Task<int> PublishBatchAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // The row locks keep a second replica from publishing the same batch.
            List<OutboxMessage> pending = await db.Set<OutboxMessage>().FromSql($"""
                SELECT * FROM outbox_messages WHERE "PublishedAt" IS NULL
                ORDER BY "Sequence" LIMIT {BatchSize} FOR UPDATE SKIP LOCKED
                """).ToListAsync(ct);
            foreach (OutboxMessage message in pending.OrderBy(message => message.Sequence))
            {
                byte[] payload = System.Text.Encoding.UTF8.GetBytes(message.Payload);
                var ack = await jetStream.PublishAsync(message.Subject, payload,
                    opts: new NatsJSPubOpts { MsgId = message.MessageId }, cancellationToken: ct);
                ack.EnsureSuccess();
                message.PublishedAt = clock.GetUtcNow();
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return pending.Count;
        }, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing outbox events failed; retrying.")]
    private partial void LogPublishFailed(Exception exception);
}
