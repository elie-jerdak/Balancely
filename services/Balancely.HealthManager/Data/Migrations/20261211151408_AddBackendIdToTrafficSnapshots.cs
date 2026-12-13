using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Balancely.HealthManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBackendIdToTrafficSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BackendId",
                table: "traffic_snapshots",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_traffic_snapshots_BackendId_CapturedAtUtc",
                table: "traffic_snapshots",
                columns: new[] { "BackendId", "CapturedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_traffic_snapshots_BackendId_CapturedAtUtc",
                table: "traffic_snapshots");

            migrationBuilder.DropColumn(
                name: "BackendId",
                table: "traffic_snapshots");
        }
    }
}
