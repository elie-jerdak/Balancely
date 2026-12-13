using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Balancely.HealthManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialAnalyticsSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "backend_health_events",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BackendId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_backend_health_events", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "backend_metric_snapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BackendId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TotalRequests = table.Column<long>(type: "bigint", nullable: false),
                    SuccessfulRequests = table.Column<long>(type: "bigint", nullable: false),
                    FailedRequests = table.Column<long>(type: "bigint", nullable: false),
                    AverageResponseTimeMs = table.Column<double>(type: "double precision", nullable: false),
                    MetricsAvailable = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_backend_metric_snapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "traffic_snapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Requests = table.Column<long>(type: "bigint", nullable: false),
                    RequestsPerSecond = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_traffic_snapshots", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_backend_health_events_BackendId_OccurredAtUtc",
                table: "backend_health_events",
                columns: new[] { "BackendId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_backend_health_events_OccurredAtUtc",
                table: "backend_health_events",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_backend_metric_snapshots_BackendId_CapturedAtUtc",
                table: "backend_metric_snapshots",
                columns: new[] { "BackendId", "CapturedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_backend_metric_snapshots_CapturedAtUtc",
                table: "backend_metric_snapshots",
                column: "CapturedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_traffic_snapshots_CapturedAtUtc",
                table: "traffic_snapshots",
                column: "CapturedAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "backend_health_events");

            migrationBuilder.DropTable(
                name: "backend_metric_snapshots");

            migrationBuilder.DropTable(
                name: "traffic_snapshots");
        }
    }
}
