using Microsoft.EntityFrameworkCore;
using Shop.Persistence;

namespace Shop.Fulfillment.Api;

internal sealed class FulfillmentDbContext(DbContextOptions<FulfillmentDbContext> options) : DbContext(options)
{
    public DbSet<WarehouseTask> Tasks => Set<WarehouseTask>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddOutbox();
        modelBuilder.Entity<WarehouseTask>(task =>
        {
            task.ToTable("tasks");
            task.HasKey(t => t.OrderId);
            task.Property(t => t.OrderId).HasMaxLength(100);
            task.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            task.Property(t => t.HandledBy).HasMaxLength(200);
            task.Property(t => t.Carrier).HasMaxLength(100);
            task.Property(t => t.TrackingNumber).HasMaxLength(50);
            task.ComplexProperty(t => t.ShipTo);
            task.Property<uint>("xmin").IsRowVersion();
            task.HasMany(t => t.Lines).WithOne().HasForeignKey("OrderId").IsRequired();
            task.Navigation(t => t.Lines).AutoInclude();
        });
        modelBuilder.Entity<WarehouseTaskLine>(line =>
        {
            line.ToTable("task_lines");
            line.Property(l => l.Sku).HasMaxLength(50);
            line.Property(l => l.Name).HasMaxLength(200);
            line.Property(l => l.UnitPrice).HasPrecision(18, 2);
        });
    }
}
