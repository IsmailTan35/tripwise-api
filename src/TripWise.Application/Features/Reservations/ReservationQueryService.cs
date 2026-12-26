using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;

namespace TripWise.Application.Features.Reservations;

internal sealed class ReservationQueryService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    ReservationReader reader) : IReservationQueryService
{
    public Task<PagedResult<ReservationDto>> ListMineAsync(ReservationListQuery query, CancellationToken cancellationToken) =>
        ListForUserAsync(currentUser.RequireUserId(), query, cancellationToken);

    public Task<PagedResult<ReservationDto>> ListForUserAsync(Guid userId, ReservationListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return reader.ListAsync(db.Reservations.AsNoTracking().Where(r => r.UserId == userId), query, cancellationToken);
    }

    public async Task<Result<ReservationDto>> GetByIdAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        var dto = await reader.FindAsync(reservationId, cancellationToken);

        // Sahibi değilse: yalnızca o seferin firmasını yönetebilen (CompanyAdmin kendi firması, Admin hepsi) görür.
        // Yetkisiz kullanıcıya 403 değil 404 döner; böylece başkasının rezervasyon kimliğinin geçerli olduğu öğrenilemez.
        if (dto is null || (dto.UserId != currentUser.UserId && !currentUser.CanManageCompany(dto.Trip.Company.Id)))
        {
            return ReservationErrors.NotFound(reservationId);
        }

        return dto;
    }

    public async Task<Result<PagedResult<ReservationDto>>> ListForCompanyAsync(AdminReservationListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // Admin: istediği firma ya da hepsi. CompanyAdmin: her zaman kendi firması; başkasını isterse 403.
        var filter = currentUser.ResolveCompanyFilter(query.CompanyId);

        if (filter.IsFailure)
        {
            return filter.Error;
        }

        var reservations = db.Reservations.AsNoTracking();

        if (filter.Value is { } companyId)
        {
            reservations = reservations.Where(r => r.Trip!.CompanyId == companyId);
        }

        if (query.TripId is { } tripId)
        {
            reservations = reservations.Where(r => r.TripId == tripId);
        }

        return await reader.ListAsync(reservations, query, cancellationToken);
    }
}
