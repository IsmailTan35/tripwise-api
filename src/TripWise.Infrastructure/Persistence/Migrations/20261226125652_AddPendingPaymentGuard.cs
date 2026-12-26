using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripWise.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bir rezervasyonun aynı anda en çok bir bekleyen (Pending) ödemesi olabilsin diye filtreli benzersiz indeks
    /// ekler. Farklı Idempotency-Key ile gelen eşzamanlı iki ödeme isteğinden yalnızca biri tahsilata gidebilir.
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
