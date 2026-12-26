using FluentValidation;

namespace TripWise.Application.Features.Assistant;

internal sealed class AssistantChatRequestValidator : AbstractValidator<AssistantChatRequest>
{
    /// <summary>Uzun metin hem model bağlamını doldurur hem de istem enjeksiyonu için alan açar.</summary>
    public const int MaxMessageLength = 2000;

    public AssistantChatRequestValidator()
    {
        RuleFor(x => x.Message)
            .Must(message => !string.IsNullOrWhiteSpace(message))
            .WithMessage("Mesaj boş olamaz.")
            .MaximumLength(MaxMessageLength)
            .WithMessage($"Mesaj en fazla {MaxMessageLength} karakter olabilir.");

        RuleFor(x => x.ConversationId)
            .Must(id => id != Guid.Empty)
            .WithMessage("Konuşma kimliği geçersiz.");
    }
}
