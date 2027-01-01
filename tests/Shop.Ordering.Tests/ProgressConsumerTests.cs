using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shop.Contracts;
using Shop.Ordering.Api;

namespace Shop.Ordering.Tests;

public sealed class ProgressConsumerTests
{
    private readonly IServiceScopeFactory _scopes = Substitute.For<IServiceScopeFactory>();
    private readonly INatsJSMsg<byte[]> _message = Substitute.For<INatsJSMsg<byte[]>>();

    [Theory]
    [InlineData("shop.fulfillment.packed.o1", "not json")]
    [InlineData("shop.fulfillment.packed.o1", "")]
    [InlineData("shop.fulfillment.packed.o1", "{}")]
    [InlineData("shop.fulfillment.packed.o1", """{"OrderId":"another"}""")]
    [InlineData("shop.fulfillment.surprise.o1", """{"OrderId":"o1"}""")]
    public async Task Unreadable_messages_are_terminated(string subject, string payload)
    {
        await HandleAsync(subject, payload);

        await _message.Received(1).AckTerminateAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
        _scopes.DidNotReceive().CreateScope();
    }

    [Fact]
    public async Task A_transient_fault_asks_for_redelivery_with_a_delay()
    {
        _scopes.CreateScope().Throws(new TimeoutException("database away"));

        await HandleAsync(Topology.Subjects.FulfillmentPacked("o1"), """{"OrderId":"o1","HandledBy":"wes","At":"2026-05-04T10:00:00Z"}""");

        await _message.Received(1).NakAsync(Arg.Is<AckOpts?>(opts => opts!.Value.NakDelay > TimeSpan.Zero), Arg.Any<CancellationToken>());
        await _message.DidNotReceive().AckAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
    }

    private Task HandleAsync(string subject, string payload)
    {
        _message.Subject.Returns(subject);
        _message.Data.Returns(Encoding.UTF8.GetBytes(payload));
        var live = new LiveOrders(Substitute.For<INatsConnection>(), NullLogger<LiveOrders>.Instance);
        var consumer = new ProgressConsumer(Substitute.For<INatsJSContext>(), _scopes, live, NullLogger<ProgressConsumer>.Instance);
        return consumer.HandleAsync(_message, TestContext.Current.CancellationToken);
    }
}
