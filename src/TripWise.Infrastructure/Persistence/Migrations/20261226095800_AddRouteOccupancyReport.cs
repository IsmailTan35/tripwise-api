using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripWise.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Doluluk raporunun T-SQL nesneleri: <c>vw_TripOccupancy</c> (sefer başına koltuk ve gelir özeti) ve onu
    /// kullanan <c>usp_GetRouteOccupancyReport</c> (güzergâh bazında toplam). EF modeli değişmez; bu yüzden
    /// Up/Down elle yazılmış ham SQL'dir. Nesnelerden biri değişecekse eski migration düzenlenmez: yeni bir
    /// migration eklenir, Up yeni tanımı (CREATE OR ALTER), Down bir önceki tanımı yazar.
    /// </summary>
    public partial class AddRouteOccupancyReport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // CREATE VIEW / CREATE PROCEDURE kendi batch'inin ilk ifadesi olmak zorundadır;
            // her migrationBuilder.Sql çağrısı ayrı bir batch olarak çalışır.
            migrationBuilder.Sql(
                """
                CREATE OR ALTER VIEW dbo.vw_TripOccupancy
                AS
                SELECT
                    t.Id         AS TripId,
                    t.CompanyId,
                    t.RouteId,
                    t.DepartureAt,
                    t.Status,
                    COUNT(ts.Id) AS TotalSeats,
                    COUNT(CASE WHEN ts.Status = N'Sold' THEN 1 END) AS SoldSeats,
                    COALESCE(SUM(CASE WHEN ts.Status = N'Sold' THEN ts.Price END), 0) AS Revenue
                FROM dbo.Trips AS t
                LEFT JOIN dbo.TripSeats AS ts ON ts.TripId = t.Id
                GROUP BY t.Id, t.CompanyId, t.RouteId, t.DepartureAt, t.Status;
                """);

            migrationBuilder.Sql(
                """
                CREATE OR ALTER PROCEDURE dbo.usp_GetRouteOccupancyReport
                    @From      datetime2,
                    @To        datetime2,
                    @CompanyId uniqueidentifier = NULL
                AS
                BEGIN
                    SET NOCOUNT ON;

                    SELECT
                        r.Id   AS RouteId,
                        r.Code AS RouteCode,
                        r.Name AS RouteName,
                        o.City AS OriginCity,
                        d.City AS DestinationCity,
                        c.Id   AS CompanyId,
                        c.Name AS CompanyName,
                        COUNT(*)          AS TripCount,
                        SUM(v.TotalSeats) AS TotalSeats,
                        SUM(v.SoldSeats)  AS SoldSeats,
                        CAST(CASE WHEN SUM(v.TotalSeats) = 0 THEN 0
                                  ELSE 1.0 * SUM(v.SoldSeats) / SUM(v.TotalSeats)
                             END AS decimal(5, 4)) AS OccupancyRate,
                        CAST(SUM(v.Revenue) AS decimal(18, 2)) AS Revenue
                    FROM dbo.vw_TripOccupancy AS v
                    INNER JOIN dbo.Routes    AS r ON r.Id = v.RouteId
                    INNER JOIN dbo.Companies AS c ON c.Id = v.CompanyId
                    INNER JOIN dbo.Stations  AS o ON o.Id = r.OriginStationId
                    INNER JOIN dbo.Stations  AS d ON d.Id = r.DestinationStationId
                    WHERE v.DepartureAt >= @From
                      AND v.DepartureAt <  @To
                      AND v.Status <> N'Cancelled'
                      AND (@CompanyId IS NULL OR v.CompanyId = @CompanyId)
                    GROUP BY r.Id, r.Code, r.Name, o.City, d.City, c.Id, c.Name
                    ORDER BY c.Name, r.Code
                    -- "@CompanyId IS NULL OR ..." kalıbında tek bir önbelleklenmiş plan her iki durum için iyi olamaz
                    -- (parameter sniffing). Rapor seyrek çalıştığı için her çağrıda yeniden derlemek ucuzdur.
                    OPTION (RECOMPILE);
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Bağımlılık sırasının tersi: önce procedure, sonra kullandığı view.
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS dbo.usp_GetRouteOccupancyReport;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS dbo.vw_TripOccupancy;");
        }
    }
}
