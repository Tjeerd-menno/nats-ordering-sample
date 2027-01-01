using System.Net.Mime;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using Npgsql;
using Shop.Contracts;
using Shop.Persistence;
using Shop.ServiceDefaults;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Shop.Ordering.Api;

public static class OrderEndpoints
{
    private const int CancelAttempts = 3;
    private const int ListLimit = 200;
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(15);

    /// <summary>The token is checked when a stream opens, so streams end regularly and clients reconnect with a fresh check.</summary>
    private static readonly TimeSpan StreamLifetime = TimeSpan.FromMinutes(2);

    public static void MapOrders(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder api = app.MapGroup("/api/ordering").RequireAuthorization();
        api.MapGet("/catalog", () => Catalog.Products).RequirePermission(Access.Permissions.OrderRead);
        api.MapGet("/me", (ClaimsPrincipal user) =>
            new Me(user.SubjectId(), [.. user.FindAll(ShopClaims.Permission).Select(claim => claim.Value)]));
        api.MapGet("/orders", ListAsync).RequirePermission(Access.Permissions.OrderRead);
        api.MapGet("/orders/{id}", GetAsync).RequirePermission(Access.Permissions.OrderRead);
        api.MapGet("/orders/live", StreamAsync).RequirePermission(Access.Permissions.OrderRead);
        api.MapPost("/orders", PlaceAsync).RequirePermission(Access.Permissions.OrderCreate);
        api.MapPost("/orders/{id}/cancel", CancelAsync).RequirePermission(Access.Permissions.OrderCancel);
    }

    private static async Task<Order[]> ListAsync(ClaimsPrincipal user, OrderingDbContext db, CancellationToken cancellationToken)
    {
        List<OrderEntity> orders = await db.VisibleTo(user).AsNoTracking()
            .OrderByDescending(order => order.PlacedAt).Take(ListLimit).ToListAsync(cancellationToken);
        return [.. orders.Select(order => order.ToContract())];
    }

    private static async Task<Results<Ok<Order>, NotFound>> GetAsync(string id, ClaimsPrincipal user, OrderingDbContext db,
        CancellationToken cancellationToken) =>
        await db.VisibleTo(user).AsNoTracking().SingleOrDefaultAsync(order => order.Id == id, cancellationToken) is { } order
            ? TypedResults.Ok(order.ToContract())
            : TypedResults.NotFound();

    private static async Task<Results<Created<Order>, ValidationProblem>> PlaceAsync(PlaceOrderRequest request, ClaimsPrincipal user,
        OrderingDbContext db, LiveOrders live, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (request.Validate() is { Count: > 0 } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        OrderEntity entity = OrderEntity.Place(user.SubjectId(), request.Lines!.OfType<StockLine>(), request.ShipTo!, clock.GetUtcNow());
        Order order = entity.ToContract();
        db.Orders.Add(entity);
        db.Enqueue($"{nameof(OrderPlaced)}-{order.Id}", Topology.Subjects.OrderPlaced(order.Id),
            new OrderPlaced(order.Id, order.CustomerId, order.Lines, order.ShipTo, order.PlacedAt), order.PlacedAt);
        await db.SaveChangesAsync(cancellationToken);
        await live.PublishAsync(order);
        return TypedResults.Created($"/api/ordering/orders/{order.Id}", order);
    }

    private static async Task<Results<Ok<Order>, NotFound, ProblemHttpResult>> CancelAsync(string id, ClaimsPrincipal user,
        OrderingDbContext db, LiveOrders live, TimeProvider clock, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            OrderEntity? entity = await db.VisibleTo(user).SingleOrDefaultAsync(order => order.Id == id, cancellationToken);
            if (entity is null)
            {
                return TypedResults.NotFound();
            }

            string subject = user.SubjectId();
            DateTimeOffset now = clock.GetUtcNow();
            if (!entity.TryMove(OrderStatus.Cancelled, now,
                subject == entity.CustomerId ? "Cancelled by the customer" : "Cancelled by the shop"))
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict,
                    detail: $"The order is {entity.Status.ToString().ToLowerInvariant()} and can no longer be cancelled.");
            }

            db.Enqueue($"{nameof(OrderCancelled)}-{id}", Topology.Subjects.OrderCancelled(id), new OrderCancelled(id, subject, now), now);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (attempt < CancelAttempts && (exception is DbUpdateConcurrencyException
                || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }))
            {
                // Warehouse progress or an identical cancel (same outbox message id) landed first: decide again on the new state.
                db.ChangeTracker.Clear();
                continue;
            }

            Order order = entity.ToContract();
            await live.PublishAsync(order);
            return TypedResults.Ok(order);
        }
    }

    /// <summary>Server-sent events; written by hand because the framework's SSE result cannot send keep-alive comments.</summary>
    private static async Task StreamAsync(HttpContext context, LiveOrders live, IOptions<JsonOptions> json, IHostApplicationLifetime lifetime)
    {
        // An open stream must not hold up shutdown.
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
        stopping.CancelAfter(StreamLifetime);
        try
        {
            await using INatsSub<Order> updates = await live.SubscribeAsync(
                context.User.HasPermission(Access.Permissions.OrderManage) ? null : context.User.SubjectId(), stopping.Token);
            context.Response.ContentType = MediaTypeNames.Text.EventStream;
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.Body.FlushAsync(stopping.Token);

            while (await NextAsync(updates, stopping.Token) is { } text)
            {
                await context.Response.WriteAsync(text, stopping.Token);
                await context.Response.Body.FlushAsync(stopping.Token);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The browser left, the stream reached its lifetime or the service is stopping.
        }

        async Task<string?> NextAsync(INatsSub<Order> updates, CancellationToken cancellationToken)
        {
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            quiet.CancelAfter(KeepAlive);
            try
            {
                while (await updates.Msgs.WaitToReadAsync(quiet.Token))
                {
                    if (updates.Msgs.TryRead(out NatsMsg<Order> message) && message.Data is { } order)
                    {
                        return $"data: {JsonSerializer.Serialize(order, json.Value.SerializerOptions)}\n\n";
                    }
                }

                return null;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return ": keep-alive\n\n";
            }
        }
    }

    /// <summary>The ownership rule: customers see their own orders, order managers see all.</summary>
    private static IQueryable<OrderEntity> VisibleTo(this OrderingDbContext db, ClaimsPrincipal user)
    {
        if (user.HasPermission(Access.Permissions.OrderManage))
        {
            return db.Orders;
        }

        string customerId = user.SubjectId();
        return db.Orders.Where(order => order.CustomerId == customerId);
    }

    private sealed record Me(string Subject, string[] Permissions);
}
