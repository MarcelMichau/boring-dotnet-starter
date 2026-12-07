using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Starter.Orders.Persistence.Migrations;

public partial class _20261204053316_AddFreeDelivery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "FreeDelivery",
            schema: "orders",
            table: "Orders",
            type: "bit",
            nullable: false,
            defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FreeDelivery",
            schema: "orders",
            table: "Orders");
    }
}
