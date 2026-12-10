using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Starter.Orders.Persistence.Migrations;

public partial class _20261202151831_InitialOrders : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "orders");

        migrationBuilder.CreateSequence(
            name: "OutboxSequence",
            schema: "orders");

        migrationBuilder.CreateTable(
            name: "AuditEntries",
            schema: "orders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Action = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                EntityType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                EntityId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ActorId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ActorType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                ClientAppId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                OnBehalfOfId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Changes = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                TraceId = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditEntries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "InboxMessages",
            schema: "orders",
            columns: table => new
            {
                MessageId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Handler = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ProcessedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InboxMessages", x => new { x.MessageId, x.Handler });
            });

        migrationBuilder.CreateTable(
            name: "Orders",
            schema: "orders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CustomerReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                DeliveryAddress = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                PlacedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ConfirmedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CancelledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CancellationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                IsExpress = table.Column<bool>(type: "bit", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Orders", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "OutboxMessages",
            schema: "orders",
            columns: table => new
            {
                SequenceNumber = table.Column<long>(type: "bigint", nullable: false),
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Type = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Payload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                OrderingKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                InitiatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                TraceParent = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Attempts = table.Column<int>(type: "int", nullable: false),
                LastError = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxMessages", x => x.SequenceNumber);
            });

        migrationBuilder.CreateTable(
            name: "OrderLines",
            schema: "orders",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Sku = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Quantity = table.Column<int>(type: "int", nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrderLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_OrderLines_Orders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "orders",
                    principalTable: "Orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AuditEntries_EntityType_EntityId",
            schema: "orders",
            table: "AuditEntries",
            columns: new[] { "EntityType", "EntityId" });

        migrationBuilder.CreateIndex(
            name: "IX_AuditEntries_OccurredAt",
            schema: "orders",
            table: "AuditEntries",
            column: "OccurredAt");

        migrationBuilder.CreateIndex(
            name: "IX_OrderLines_OrderId",
            schema: "orders",
            table: "OrderLines",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessages_Id",
            schema: "orders",
            table: "OutboxMessages",
            column: "Id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessages_Unsent",
            schema: "orders",
            table: "OutboxMessages",
            column: "SequenceNumber",
            filter: "[SentAt] IS NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AuditEntries",
            schema: "orders");

        migrationBuilder.DropTable(
            name: "InboxMessages",
            schema: "orders");

        migrationBuilder.DropTable(
            name: "OrderLines",
            schema: "orders");

        migrationBuilder.DropTable(
            name: "OutboxMessages",
            schema: "orders");

        migrationBuilder.DropSequence(
            name: "OutboxSequence",
            schema: "orders");

        migrationBuilder.DropTable(
            name: "Orders",
            schema: "orders");
    }
}
