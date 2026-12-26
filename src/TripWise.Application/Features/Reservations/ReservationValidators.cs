using FluentValidation;
using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Reservations;

/// <summary>
/// Format rules. "At most 5 seats" is a business rule (policy document) and is returned by the service with 422; here
/// we only check whether the request makes sense. The service runs this validator itself, because the assistant
/// tool sends the command without going through the HTTP filter.
/// </summary>
internal sealed class CreateReservationDraftCommandValidator : AbstractValidator<CreateReservationDraftCommand>
{
    public CreateReservationDraftCommandValidator()
    {
        RuleFor(x => x.TripId).NotEmpty().WithMessage("Sefer zorunludur.");

        RuleFor(x => x.SeatNumbers)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("En az bir koltuk seçilmelidir.")
            .Must(numbers => numbers.All(n => n > 0)).WithMessage("Koltuk numaraları pozitif olmalıdır.")
            .Must(numbers => numbers.Distinct().Count() == numbers.Count).WithMessage("Aynı koltuk iki kez seçilemez.");
    }
}

internal sealed class ConfirmReservationRequestValidator : AbstractValidator<ConfirmReservationRequest>
{
    public const int MaxNameLength = 100;

    public ConfirmReservationRequestValidator()
    {
        RuleFor(x => x.Passengers)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Her koltuk için yolcu bilgisi zorunludur.")
            .Must(p => p!.Select(x => x.SeatNumber).Distinct().Count() == p!.Count)
            .WithMessage("Aynı koltuğa iki yolcu yazılamaz.");

        RuleForEach(x => x.Passengers).ChildRules(passenger =>
        {
            passenger.RuleFor(p => p.FirstName)
                .NotEmpty().WithMessage("Yolcu adı zorunludur.")
                .MaximumLength(MaxNameLength).WithMessage($"Yolcu adı en fazla {MaxNameLength} karakter olabilir.");

            passenger.RuleFor(p => p.LastName)
                .NotEmpty().WithMessage("Yolcu soyadı zorunludur.")
                .MaximumLength(MaxNameLength).WithMessage($"Yolcu soyadı en fazla {MaxNameLength} karakter olabilir.");

            passenger.RuleFor(p => p.Gender).IsInEnum().WithMessage("Cinsiyet geçersiz.");

            passenger.RuleFor(p => p.IdentityNumber)
                .MaximumLength(20).WithMessage("Kimlik numarası en fazla 20 karakter olabilir.");
        });

        RuleFor(x => x.ContactEmail)
            .MaximumLength(256).WithMessage("E-posta en fazla 256 karakter olabilir.")
            .EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.ContactEmail)).WithMessage("Geçerli bir e-posta adresi girin.");

        RuleFor(x => x.ContactPhone).MaximumLength(30).WithMessage("Telefon en fazla 30 karakter olabilir.");
    }
}

internal sealed class CancelReservationRequestValidator : AbstractValidator<CancelReservationRequest>
{
    public CancelReservationRequestValidator()
    {
        RuleFor(x => x.Reason).MaximumLength(500).WithMessage("İptal nedeni en fazla 500 karakter olabilir.");
    }
}

internal sealed class ReservationListQueryValidator : PageRequestValidator<ReservationListQuery>
{
    public ReservationListQueryValidator()
    {
        RuleFor(x => x.Status).IsInEnum().WithMessage("Durum geçersiz.");
    }
}

internal sealed class AdminReservationListQueryValidator : PageRequestValidator<AdminReservationListQuery>
{
    public AdminReservationListQueryValidator()
    {
        RuleFor(x => x.Status).IsInEnum().WithMessage("Durum geçersiz.");
    }
}
