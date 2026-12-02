using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Starter.Modularity.Persistence;

namespace Starter.Orders.Persistence.Migrations;

[DbContext(typeof(OrdersDbContext))]
[Migration("20261202204500_GrantRuntimeAccess")]
public sealed class GrantRuntimeAccess : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.GrantRuntimeAccess("orders");
        migrationBuilder.MakeAuditEntriesInsertOnly("orders");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RevokeAuditEntriesRestriction("orders");
        migrationBuilder.RevokeRuntimeAccess("orders");
    }
}
