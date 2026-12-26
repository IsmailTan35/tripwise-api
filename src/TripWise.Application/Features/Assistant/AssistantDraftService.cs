using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Assistant;

/// <summary>
/// Confirmation by the user of a draft prepared by the assistant. The model cannot invoke this step: it is not a tool,
/// it comes only from an HTTP request made with the user's own session (<c>POST /api/assistant/drafts/{id}/confirm</c>).
/// The authorization boundary is here, not in the prompt.
/// </summary>
public interface IAssistantDraftService
{
    /// <summary>
    /// Writes the passengers to the draft and moves it to the awaiting-payment state; payment is made through the regular
    /// <c>POST /api/reservations/{id}/payments</c> endpoint. Errors: <c>assistant.draft_not_found</c> (404: no such draft,
    /// someone else's, or not created by the assistant) and all <see cref="IReservationService.ConfirmAsync"/> errors.
    /// </summary>
    Task<Result<ReservationDto>> ConfirmAsync(Guid draftId, ConfirmReservationRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Thin wrapper: the confirmation rules (expiry, passenger-seat matching, state transition) live in
/// <see cref="IReservationService"/> and are not repeated here. The only thing added is the scope check: the record
/// must belong to the caller and must have been created by the assistant.
/// </summary>
internal sealed class AssistantDraftService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IReservationService reservations) : IAssistantDraftService
{
    public async Task<Result<ReservationDto>> ConfirmAsync(Guid draftId, ConfirmReservationRequest request, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();

        // Three conditions in one query: someone else's draft, a reservation opened from the web and a non-existent id
        // all yield the same 404; whether the id exists does not leak.
        var isAssistantDraftOfCaller = await db.Reservations
            .AsNoTracking()
            .AnyAsync(r => r.Id == draftId && r.UserId == userId && r.Source == ReservationSource.Assistant, cancellationToken);

        if (!isAssistantDraftOfCaller)
        {
            return AssistantErrors.DraftNotFound(draftId);
        }

        return await reservations.ConfirmAsync(draftId, request, cancellationToken);
    }
}

internal sealed class AssistantDraftInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration) =>
        services.AddScoped<IAssistantDraftService, AssistantDraftService>();
}
