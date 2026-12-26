using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Persistence;
using TripWise.Domain.Assistant;
using TripWise.Domain.Companies;
using TripWise.Domain.Identity;
using TripWise.Domain.Knowledge;
using TripWise.Domain.Messaging;
using TripWise.Domain.Payments;
using TripWise.Domain.Reservations;
using TripWise.Domain.Routes;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Identity;
using TripWise.Infrastructure.Persistence.Converters;

namespace TripWise.Infrastructure.Persistence;

/// <summary>
/// Uygulamanın tek veritabanı bağlamı: alan tabloları ve Identity tabloları (AspNetUsers, AspNetRoles...) aynı
/// veritabanında ve aynı transaction sınırında durur.
/// </summary>
public sealed class TripWiseDbContext(DbContextOptions<TripWiseDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IApplicationDbContext
{
    public DbSet<Company> Companies => Set<Company>();

    public DbSet<Bus> Buses => Set<Bus>();

    public DbSet<Seat> Seats => Set<Seat>();

    public DbSet<Amenity> Amenities => Set<Amenity>();

    public DbSet<Station> Stations => Set<Station>();

    public DbSet<Route> Routes => Set<Route>();

    public DbSet<RouteStop> RouteStops => Set<RouteStop>();

    public DbSet<Trip> Trips => Set<Trip>();

    public DbSet<TripSeat> TripSeats => Set<TripSeat>();

    public DbSet<Passenger> Passengers => Set<Passenger>();

    public DbSet<Reservation> Reservations => Set<Reservation>();

    public DbSet<ReservationItem> ReservationItems => Set<ReservationItem>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<KnowledgeDocument> KnowledgeDocuments => Set<KnowledgeDocument>();

    public DbSet<KnowledgeChunk> KnowledgeChunks => Set<KnowledgeChunk>();

    public DbSet<AssistantConversation> AssistantConversations => Set<AssistantConversation>();

    public DbSet<AssistantMessage> AssistantMessages => Set<AssistantMessage>();

    public DbSet<AiCallLog> AiCallLogs => Set<AiCallLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // Önce Identity kendi tablolarını tanımlar, sonra bu derlemedeki tüm IEntityTypeConfiguration sınıfları
        // uygulanır. Yeni varlık yapılandırması eklemek için bu dosyaya dokunmak gerekmez.
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(InfrastructureAssembly.Instance);
    }

    /// <summary>Tür bazında kurallar: her varlıkta tek tek yazmak yerine bir kez burada tanımlanır.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Para: decimal(10,2). Farklı hassasiyet isteyen sütun kendi yapılandırmasında ezer.
        configurationBuilder.Properties<decimal>().HavePrecision(10, 2);

        // Zaman: UTC saklanır, UTC okunur.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();

        // Enum'lar sayı yerine ad olarak saklanır: veritabanı okunaklı olur, enum'a araya değer eklemek güvenlidir.
        configurationBuilder.Properties<BusLayout>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<TripStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<TripSeatStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<ReservationStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<ReservationSource>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<Gender>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<PaymentStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<AssistantMessageRole>().HaveConversion<string>().HaveMaxLength(20);
    }
}
