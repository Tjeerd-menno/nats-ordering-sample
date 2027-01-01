using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NATS.Client.ObjectStore;
using Npgsql;
using Shop.Contracts;
using Shop.Persistence;
using Shop.ServiceDefaults;
using static Shop.Contracts.Access;

namespace Shop.Fulfillment.Api;

internal sealed record ShipRequest(string? Carrier);

internal sealed record RestockRequest(int Quantity);

internal static class FulfillmentEndpoints
{
    public static void MapFulfillment(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder api = app.MapGroup("/api/fulfillment");
        api.MapGet("/tasks", ListTasksAsync).RequirePermission(Permissions.FulfillmentRead);
        api.MapPost("/tasks/{orderId}/pack", PackAsync).RequirePermission(Permissions.FulfillmentProcess);
        api.MapPost("/tasks/{orderId}/ship", ShipAsync).RequirePermission(Permissions.FulfillmentProcess);
        api.MapGet("/tasks/{orderId}/packing-slip", PackingSlipAsync).RequirePermission(Permissions.FulfillmentRead);
        api.MapGet("/stock", StockAsync).RequirePermission(Permissions.InventoryRead);
        api.MapPost("/stock/{sku}/restock", RestockAsync).RequirePermission(Permissions.InventoryRestock);
    }

    private static async Task<IEnumerable<FulfillmentTask>> ListTasksAsync(FulfillmentDbContext db, CancellationToken cancellationToken)
    {
        List<WarehouseTask> tasks = await db.Tasks.AsNoTracking()
            .OrderBy(task => task.Status != FulfillmentStatus.ReadyToPack && task.Status != FulfillmentStatus.Packed)
            .ThenBy(task => task.CreatedAt)
            .ToListAsync(cancellationToken);
        return tasks.Select(task => task.ToContract());
    }

    private static async Task<IResult> PackAsync(string orderId, ClaimsPrincipal user, FulfillmentDbContext db,
        INatsObjContext objects, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Tasks.FindAsync([orderId], cancellationToken) is not { } task)
        {
            return Results.NotFound();
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (!task.TryPack(user.SubjectId(), now))
        {
            return Conflict($"The task is {task.Status} and cannot be packed.");
        }

        // Stored before the commit, so a packed task always has its slip. If the commit loses a race the slip stays unused.
        INatsObjStore slips = await objects.GetObjectStoreAsync(Topology.Buckets.PackingSlips, cancellationToken);
        await slips.PutAsync(PackingSlip.ObjectName(orderId), Encoding.UTF8.GetBytes(PackingSlip.Render(task)), cancellationToken);
        db.Enqueue($"{nameof(FulfillmentPacked)}-{orderId}", Topology.Subjects.FulfillmentPacked(orderId),
            new FulfillmentPacked(orderId, task.HandledBy!, now), now);
        return await SaveAsync(db, task, cancellationToken);
    }

    private static async Task<IResult> ShipAsync(string orderId, ShipRequest? request, ClaimsPrincipal user,
        FulfillmentDbContext db, InventoryClient inventory, TimeProvider clock, CancellationToken cancellationToken)
    {
        string carrier = request?.Carrier?.Trim() ?? "";
        if (carrier.Length is 0 or > 100)
        {
            return Invalid("carrier", "Enter a carrier of at most 100 characters.");
        }

        if (await db.Tasks.FindAsync([orderId], cancellationToken) is not { } task)
        {
            return Results.NotFound();
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (!task.TryShip(user.SubjectId(), carrier, now))
        {
            return Conflict($"The task is {task.Status} and cannot be shipped.");
        }

        // Commit and release exclude each other, so after this a cancellation can no longer close the task. Should the
        // save below fail, the task stays Packed and shipping it again repeats the commit without effect.
        InventoryResult committed = await inventory.CommitAsync(orderId, cancellationToken);
        if (!committed.Success)
        {
            return Conflict($"The task cannot be shipped. {committed.Reason}");
        }

        db.Enqueue($"{nameof(FulfillmentShipped)}-{orderId}", Topology.Subjects.FulfillmentShipped(orderId),
            new FulfillmentShipped(orderId, carrier, task.TrackingNumber!, now), now);
        return await SaveAsync(db, task, cancellationToken);
    }

    private static async Task<IResult> PackingSlipAsync(string orderId, FulfillmentDbContext db, INatsObjContext objects,
        CancellationToken cancellationToken)
    {
        // HandledBy is set by packing. An unused slip of a pack that lost a race is not shown.
        if (!await db.Tasks.AnyAsync(task => task.OrderId == orderId && task.HandledBy != null, cancellationToken))
        {
            return Results.NotFound();
        }

        INatsObjStore slips = await objects.GetObjectStoreAsync(Topology.Buckets.PackingSlips, cancellationToken);
        return Results.Text(Encoding.UTF8.GetString(await slips.GetBytesAsync(PackingSlip.ObjectName(orderId), cancellationToken)));
    }

    private static async Task<IReadOnlyList<StockItem>> StockAsync(InventoryClient inventory, CancellationToken cancellationToken) =>
        (await inventory.ListAsync(cancellationToken)).Items;

    private static async Task<IResult> RestockAsync(string sku, RestockRequest? request, InventoryClient inventory,
        CancellationToken cancellationToken)
    {
        if (Catalog.Find(sku) is null)
        {
            return Results.NotFound();
        }

        return request is not { Quantity: >= 1 and <= 1000 }
            ? Invalid("quantity", "Enter a quantity from 1 to 1000.")
            : Results.Ok((await inventory.RestockAsync(sku, request.Quantity, cancellationToken)).Items);
    }

    private static async Task<IResult> SaveAsync(FulfillmentDbContext db, WarehouseTask task,
        CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(task.ToContract());
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The loser of a race fails on xmin, or on the winner's outbox message id when that insert runs first.
            return Conflict("The task was changed by someone else. Reload and try again.");
        }
    }

    private static IResult Conflict(string detail) => Results.Problem(detail, statusCode: StatusCodes.Status409Conflict);

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
