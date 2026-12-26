using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripWise.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Adds a filtered unique index so that a reservation can have at most one pending payment at a time.
    /// Of two concurrent payment requests with different Idempotency-Key values, only one can reach the charge.
    /// </summary>
    public partial class AddPendingPaymentGuard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Payments_ReservationId_Pending",
                table: "Payments",
                column: "ReservationId",
                unique: true,
                filter: "[Status] = N'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payments_ReservationId_Pending",
                table: "Payments");
        }
    }
}
