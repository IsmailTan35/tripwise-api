using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripWise.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTripSearchCoveringIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TripSeats_TripId_Status",
                table: "TripSeats");

            migrationBuilder.DropIndex(
                name: "IX_Trips_RouteId_DepartureAt",
                table: "Trips");

            migrationBuilder.CreateIndex(
                name: "IX_TripSeats_TripId_Status",
                table: "TripSeats",
                columns: new[] { "TripId", "Status" })
                .Annotation("SqlServer:Include", new[] { "SeatId", "HeldUntil", "Price" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_RouteId_DepartureAt",
                table: "Trips",
                columns: new[] { "RouteId", "DepartureAt" })
                .Annotation("SqlServer:Include", new[] { "Status", "BasePrice", "BusId", "CompanyId", "ArrivalAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TripSeats_TripId_Status",
                table: "TripSeats");

            migrationBuilder.DropIndex(
                name: "IX_Trips_RouteId_DepartureAt",
                table: "Trips");

            migrationBuilder.CreateIndex(
                name: "IX_TripSeats_TripId_Status",
                table: "TripSeats",
                columns: new[] { "TripId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_RouteId_DepartureAt",
                table: "Trips",
                columns: new[] { "RouteId", "DepartureAt" });
        }
    }
}
