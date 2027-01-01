using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Shop.Ordering.Api.Migrations;

/// <inheritdoc />
public partial class _20270101094108_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "orders",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CustomerId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                PlacedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                TrackingNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                StatusReason = table.Column<string>(type: "text", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                ShipTo_City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ShipTo_Country = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                ShipTo_PostalCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ShipTo_Recipient = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ShipTo_Street = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                History = table.Column<string>(type: "jsonb", nullable: false),
                Lines = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_orders", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            columns: table => new
            {
                Sequence = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                MessageId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Payload = table.Column<string>(type: "jsonb", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outbox_messages", x => x.Sequence);
            });

        migrationBuilder.CreateIndex(
            name: "IX_orders_CustomerId_PlacedAt",
            table: "orders",
            columns: new[] { "CustomerId", "PlacedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_orders_PlacedAt",
            table: "orders",
            column: "PlacedAt");

        migrationBuilder.CreateIndex(
            name: "IX_outbox_messages_MessageId",
            table: "outbox_messages",
            column: "MessageId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_outbox_pending",
            table: "outbox_messages",
            column: "Sequence",
            filter: "\"PublishedAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "orders");

        migrationBuilder.DropTable(
            name: "outbox_messages");
    }
}
