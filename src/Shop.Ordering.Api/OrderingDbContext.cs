using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Shop.Persistence;

namespace Shop.Ordering.Api;

public sealed class OrderingDbContext(DbContextOptions<OrderingDbContext> options) : DbContext(options)
{
    public DbSet<OrderEntity> Orders => Set<OrderEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddOutbox();
        modelBuilder.Entity<OrderEntity>(order =>
        {
            order.ToTable("orders");
            order.HasKey(o => o.Id);
            order.Property(o => o.Id).HasMaxLength(32);
            order.Property(o => o.CustomerId).HasMaxLength(200);
            order.Property(o => o.Total).HasPrecision(12, 2);
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.TrackingNumber).HasMaxLength(100);
            order.Property(o => o.Version).IsRowVersion();
            order.HasIndex(o => new { o.CustomerId, o.PlacedAt });
            order.HasIndex(o => o.PlacedAt);
            order.ComplexProperty(o => o.ShipTo, address =>
            {
                address.Property(a => a.Recipient).HasMaxLength(PlaceOrderRequest.MaxRecipient);
                address.Property(a => a.Street).HasMaxLength(PlaceOrderRequest.MaxStreet);
                address.Property(a => a.City).HasMaxLength(PlaceOrderRequest.MaxCity);
                address.Property(a => a.PostalCode).HasMaxLength(PlaceOrderRequest.MaxPostalCode);
                address.Property(a => a.Country).HasMaxLength(PlaceOrderRequest.MaxCountry);
            });
            // Always read and written with their order, so JSON columns: they keep their sequence, and
            // appending history updates the order row, which xmin then protects.
            order.ComplexCollection(o => o.Lines, lines => lines.ToJson());
            order.ComplexCollection(o => o.History, history =>
            {
                history.ToJson();
                history.Property(entry => entry.Status).HasConversion<string>();
            });
        });
    }
}

/// <summary>Lets "dotnet ef migrations add" run without configuration or a database.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<OrderingDbContext>
{
    public OrderingDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<OrderingDbContext>().UseNpgsql().Options);
}
