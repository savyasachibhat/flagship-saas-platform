using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SupportHub.Api.Migrations;

/// <inheritdoc />
public partial class _20261229103106_AddBilling : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IdempotentRequests",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                IdempotencyKey = table.Column<string>(type: "nvarchar(450)", nullable: false),
                Endpoint = table.Column<string>(type: "nvarchar(max)", nullable: false),
                TenantSubscriptionId = table.Column<int>(type: "int", nullable: false),
                ResponseBodyJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IdempotentRequests", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ProcessedWebhookEvents",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                StripeEventId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                EventType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ProcessedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProcessedWebhookEvents", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SubscriptionPlans",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(450)", nullable: false),
                Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                PriceInPaise = table.Column<long>(type: "bigint", nullable: false),
                Currency = table.Column<string>(type: "nvarchar(max)", nullable: false),
                BillingPeriodLabel = table.Column<string>(type: "nvarchar(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SubscriptionPlans", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TenantSubscriptions",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PlanId = table.Column<int>(type: "int", nullable: false),
                PlanName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                BillingEmail = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Status = table.Column<int>(type: "int", nullable: false),
                AmountInPaise = table.Column<long>(type: "bigint", nullable: false),
                Currency = table.Column<string>(type: "nvarchar(max)", nullable: false),
                StripeCheckoutSessionId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ActivatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TenantSubscriptions", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_IdempotentRequests_IdempotencyKey",
            table: "IdempotentRequests",
            column: "IdempotencyKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProcessedWebhookEvents_StripeEventId",
            table: "ProcessedWebhookEvents",
            column: "StripeEventId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SubscriptionPlans_Name",
            table: "SubscriptionPlans",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TenantSubscriptions_StripeCheckoutSessionId",
            table: "TenantSubscriptions",
            column: "StripeCheckoutSessionId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "IdempotentRequests");

        migrationBuilder.DropTable(
            name: "ProcessedWebhookEvents");

        migrationBuilder.DropTable(
            name: "SubscriptionPlans");

        migrationBuilder.DropTable(
            name: "TenantSubscriptions");
    }
}
