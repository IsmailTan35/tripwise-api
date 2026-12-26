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
/// Asistanın hazırladığı taslağın kullanıcı tarafından onaylanması. Bu adımı model çağıramaz: bir araç değildir,
/// yalnızca kullanıcının kendi oturumuyla yaptığı HTTP isteğinden (<c>POST /api/assistant/drafts/{id}/confirm</c>)
/// gelir. Yetki sınırı istemde değil buradadır.
/// </summary>
public interface IAssistantDraftService
{
    /// <summary>
    /// Taslağa yolcuları yazar ve ödeme bekleyen duruma geçirir; ödeme normal <c>POST /api/reservations/{id}/payments</c>
    /// uç noktasından yapılır. Hatalar: <c>assistant.draft_not_found</c> (404: taslak yok, başkasının ya da asistan
    /// kaynaklı değil) ve <see cref="IReservationService.ConfirmAsync"/> hatalarının tümü.
    /// </summary>
    Task<Result<ReservationDto>> ConfirmAsync(Guid draftId, ConfirmReservationRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// İnce sarmalayıcı: onay kuralları (süre, yolcu-koltuk eşleşmesi, durum geçişi) <see cref="IReservationService"/>
/// içindedir ve burada yinelenmez. Eklenen tek şey kapsam denetimidir: kayıt çağıranın olmalı ve asistan
/// tarafından oluşturulmuş olmalıdır.
/// </summary>
internal sealed class AssistantDraftService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IReservationService reservations) : IAssistantDraftService
{
    public async Task<Result<ReservationDto>> ConfirmAsync(Guid draftId, ConfirmReservationRequest request, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();

        // Üç koşul tek sorguda: başkasının taslağı, web'den açılmış rezervasyon ve var olmayan kimlik aynı 404'ü
        // verir; kimliğin var olduğu bilgisi sızmaz.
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
