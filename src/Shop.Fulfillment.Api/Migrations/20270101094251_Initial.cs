using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Shop.Fulfillment.Api.Migrations;

/// <inheritdoc />
public partial class _20270101094251_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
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

        migrationBuilder.CreateTable(
            name: "tasks",
            columns: table => new
            {
                OrderId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                HandledBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Carrier = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                TrackingNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Reason = table.Column<string>(type: "text", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                ShipTo_City = table.Column<string>(type: "text", nullable: false),
                ShipTo_Country = table.Column<string>(type: "text", nullable: false),
                ShipTo_PostalCode = table.Column<string>(type: "text", nullable: false),
                ShipTo_Recipient = table.Column<string>(type: "text", nullable: false),
                ShipTo_Street = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_tasks", x => x.OrderId);
            });

        migrationBuilder.CreateTable(
            name: "task_lines",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Sku = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Quantity = table.Column<int>(type: "integer", nullable: false),
                UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                OrderId = table.Column<string>(type: "character varying(100)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_task_lines", x => x.Id);
                table.ForeignKey(
                    name: "FK_task_lines_tasks_OrderId",
                    column: x => x.OrderId,
                    principalTable: "tasks",
                    principalColumn: "OrderId",
                    onDelete: ReferentialAction.Cascade);
            });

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

        migrationBuilder.CreateIndex(
            name: "IX_task_lines_OrderId",
            table: "task_lines",
            column: "OrderId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "outbox_messages");

        migrationBuilder.DropTable(
            name: "task_lines");

        migrationBuilder.DropTable(
            name: "tasks");
    }
}
