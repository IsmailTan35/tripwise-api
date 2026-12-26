using System.Linq.Expressions;
using FluentValidation;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Companies;

/// <summary>
/// Yönetim güncellemelerinde iyimser eşzamanlılık (optimistic concurrency): istemci, kaydı okurken aldığı
/// <c>rowVersion</c> değerini geri gönderir; kayıt arada değiştiyse güncelleme 409 ile reddedilir.
/// </summary>
internal static class RowVersionGuard
{
    public static AppError Conflict() => AppError.Conflict(
        "concurrency.conflict",
        "Kayıt siz okuduktan sonra başkası tarafından değiştirildi. Güncel hâlini yükleyip yeniden deneyin.");

    /// <summary>
    /// İki aşamalı denetim. (1) Yüklenen satırın sürümü istemcinin gönderdiğiyle aynı mı? Değilse hemen 409.
    /// (2) EF'e "özgün değer"i istemcinin sürümü olarak verir: UPDATE'e <c>AND RowVersion = @istemcininSürümü</c>
    /// koşulu eklenir. Biz okuduktan sonra, kaydetmeden önce başkası yazarsa 0 satır etkilenir ve EF
    /// DbUpdateConcurrencyException fırlatır (GlobalExceptionHandler bunu da 409'a çevirir).
    /// </summary>
    /// <returns>Çakışma varsa hata, yoksa <c>null</c>.</returns>
    public static AppError? Expect<TEntity>(
        IApplicationDbContext db,
        TEntity entity,
        Expression<Func<TEntity, byte[]>> rowVersion,
        byte[] expected)
        where TEntity : class
    {
        var property = db.Entry(entity).Property(rowVersion);

        // Diziler başvuruyla karşılaştırılır; içerik karşılaştırması için SequenceEqual.
        if (!property.CurrentValue.AsSpan().SequenceEqual(expected))
        {
            return Conflict();
        }

        property.OriginalValue = expected;
        return null;
    }

    /// <summary>Güncelleme gövdelerindeki <c>rowVersion</c> alanı için ortak kural: zorunlu ve 8 bayt.</summary>
    public static IRuleBuilderOptions<T, byte[]?> RequiredRowVersion<T>(this IRuleBuilder<T, byte[]?> rule) => rule
        .NotEmpty().WithMessage("rowVersion zorunludur: kaydı okurken gelen değeri geri gönderin.")
        .Must(value => value is null || value.Length == 8).WithMessage("rowVersion geçersiz.");
}
