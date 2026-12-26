using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using TripWise.Domain.Assistant;
using TripWise.Domain.Companies;
using TripWise.Domain.Identity;
using TripWise.Domain.Knowledge;
using TripWise.Domain.Messaging;
using TripWise.Domain.Payments;
using TripWise.Domain.Reservations;
using TripWise.Domain.Routes;
using TripWise.Domain.Trips;

namespace TripWise.Application.Common.Persistence;

/// <summary>
/// Uygulama servislerinin veritabanına açılan kapısı. Gerçek sınıf (<c>TripWiseDbContext</c>) Infrastructure
/// katmanındadır; Application yalnızca bu arayüzü bilir. Ayrı repository sınıfları yoktur: <c>DbSet</c> zaten
/// repository, <c>DbContext</c> zaten unit of work'tür ve LINQ izdüşümleri doğrudan yazılabilir.
/// </summary>
/// <remarks>Kullanıcılar (AspNetUsers) burada yoktur; onlara Identity'nin <c>UserManager</c> sınıfıyla erişilir.</remarks>
public interface IApplicationDbContext
{
    DbSet<Company> Companies { get; }

    DbSet<Bus> Buses { get; }

    DbSet<Seat> Seats { get; }

    DbSet<Amenity> Amenities { get; }

    DbSet<Station> Stations { get; }

    DbSet<Route> Routes { get; }

    DbSet<RouteStop> RouteStops { get; }

    DbSet<Trip> Trips { get; }

    DbSet<TripSeat> TripSeats { get; }

    DbSet<Passenger> Passengers { get; }

    DbSet<Reservation> Reservations { get; }

    DbSet<ReservationItem> ReservationItems { get; }

    DbSet<Payment> Payments { get; }

    DbSet<IdempotencyRecord> IdempotencyRecords { get; }

    DbSet<OutboxMessage> OutboxMessages { get; }

    DbSet<RefreshToken> RefreshTokens { get; }

    DbSet<KnowledgeDocument> KnowledgeDocuments { get; }

    DbSet<KnowledgeChunk> KnowledgeChunks { get; }

    DbSet<AssistantConversation> AssistantConversations { get; }

    DbSet<AssistantMessage> AssistantMessages { get; }

    DbSet<AiCallLog> AiCallLogs { get; }

    /// <summary>Transaction açmak ve ham SQL çalıştırmak için.</summary>
    DatabaseFacade Database { get; }

    /// <summary>Bir varlığın izleme durumuna erişim (ör. eşzamanlılık denetimi için özgün RowVersion değerini vermek).</summary>
    EntityEntry<TEntity> Entry<TEntity>(TEntity entity)
        where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
