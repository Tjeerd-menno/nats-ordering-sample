using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shop.Contracts;
using Shop.Fulfillment.Api;

namespace Shop.Warehouse.Tests;

public sealed class OrderEventConsumerTests
{
    private readonly INatsConnection _nats = Substitute.For<INatsConnection>();

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task An_unreadable_event_is_terminated(string payload)
    {
        INatsJSMsg<byte[]> message = Message(Topology.Subjects.OrderPlaced("o1"), payload, delivery: 1);

        await Consumer().HandleAsync(message, TestContext.Current.CancellationToken);

        await message.Received(1).AckTerminateAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
        await message.DidNotReceive().NakAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 8)]
    [InlineData(10, 60)]
    public async Task A_transient_fault_is_retried_with_a_growing_delay(ulong delivery, int seconds)
    {
        _nats.RequestAsync<ReleaseStock, InventoryResult>(default!, default!, cancellationToken: TestContext.Current.CancellationToken)
            .ThrowsAsyncForAnyArgs(new NatsNoRespondersException());
        INatsJSMsg<byte[]> message = Message(Topology.Subjects.OrderCancelled("o1"),
            """{"OrderId":"o1","CancelledBy":"carla","At":"2027-01-01T00:00:00Z"}""", delivery);

        await Consumer().HandleAsync(message, TestContext.Current.CancellationToken);

        await message.Received(1).NakAsync(Arg.Is<AckOpts?>(opts => opts!.Value.NakDelay == TimeSpan.FromSeconds(seconds)), Arg.Any<CancellationToken>());
        await message.DidNotReceive().AckAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
    }

    private OrderEventConsumer Consumer()
    {
        ServiceProvider services = new ServiceCollection()
            .AddDbContext<FulfillmentDbContext>(options => options.UseNpgsql("Host=unused"))
            .AddSingleton(_nats)
            .AddSingleton(TimeProvider.System)
            .AddSingleton<InventoryClient>()
            .AddScoped<OrderEventHandler>()
            .BuildServiceProvider();
        return new OrderEventConsumer(Substitute.For<INatsJSContext>(), services.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System, NullLogger<OrderEventConsumer>.Instance);
    }

    private static INatsJSMsg<byte[]> Message(string subject, string payload, ulong delivery)
    {
        INatsJSMsg<byte[]> message = Substitute.For<INatsJSMsg<byte[]>>();
        message.Subject.Returns(subject);
        message.Data.Returns(System.Text.Encoding.UTF8.GetBytes(payload));
        message.Metadata.Returns(new NatsJSMsgMetadata { NumDelivered = delivery });
        return message;
    }
}
