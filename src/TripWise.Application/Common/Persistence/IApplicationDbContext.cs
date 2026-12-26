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
/// The application services' gateway to the database. The real class (<c>TripWiseDbContext</c>) lives in the
/// Infrastructure layer; Application knows only this interface. There are no separate repository classes: <c>DbSet</c>
/// already is a repository, <c>DbContext</c> already is a unit of work, and LINQ projections can be written directly.
/// </summary>
/// <remarks>Users (AspNetUsers) are not here; they are accessed through Identity's <c>UserManager</c> class.</remarks>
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

    /// <summary>For opening transactions and running raw SQL.</summary>
    DatabaseFacade Database { get; }

    /// <summary>Access to an entity's tracking state (e.g. to supply the original RowVersion value for the concurrency check).</summary>
    EntityEntry<TEntity> Entry<TEntity>(TEntity entity)
        where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
