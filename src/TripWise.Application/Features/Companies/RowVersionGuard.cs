using System.Linq.Expressions;
using FluentValidation;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Companies;

/// <summary>
/// Optimistic concurrency in admin updates: the client sends back the <c>rowVersion</c> value it received when
/// reading the record; if the record changed in the meantime the update is rejected with 409.
/// </summary>
internal static class RowVersionGuard
{
    public static AppError Conflict() => AppError.Conflict(
        "concurrency.conflict",
        "Kayıt siz okuduktan sonra başkası tarafından değiştirildi. Güncel hâlini yükleyip yeniden deneyin.");

    /// <summary>
    /// Two-stage check. (1) Is the version of the loaded row the same as the one the client sent? If not, 409 right away.
    /// (2) Gives EF the client's version as the "original value": the condition <c>AND RowVersion = @clientVersion</c>
    /// is added to the UPDATE. If someone else writes after we read but before we save, 0 rows are affected and EF
    /// throws DbUpdateConcurrencyException (GlobalExceptionHandler maps that to 409 as well).
    /// </summary>
    /// <returns>An error if there is a conflict, otherwise <c>null</c>.</returns>
    public static AppError? Expect<TEntity>(
        IApplicationDbContext db,
        TEntity entity,
        Expression<Func<TEntity, byte[]>> rowVersion,
        byte[] expected)
        where TEntity : class
    {
        var property = db.Entry(entity).Property(rowVersion);

        // Arrays are compared by reference; SequenceEqual for a content comparison.
        if (!property.CurrentValue.AsSpan().SequenceEqual(expected))
        {
            return Conflict();
        }

        property.OriginalValue = expected;
        return null;
    }

    /// <summary>Shared rule for the <c>rowVersion</c> field in update bodies: required and 8 bytes.</summary>
    public static IRuleBuilderOptions<T, byte[]?> RequiredRowVersion<T>(this IRuleBuilder<T, byte[]?> rule) => rule
        .NotEmpty().WithMessage("rowVersion zorunludur: kaydı okurken gelen değeri geri gönderin.")
        .Must(value => value is null || value.Length == 8).WithMessage("rowVersion geçersiz.");
}
