using FluentValidation;

namespace TripWise.Application.Features.Knowledge;

internal sealed class AskKnowledgeRequestValidator : AbstractValidator<AskKnowledgeRequest>
{
    public const int MinQuestionLength = 3;
    public const int MaxQuestionLength = 1000;
    public const int MaxCompanyLength = 50;

    public AskKnowledgeRequestValidator()
    {
        RuleFor(x => x.Question)
            .Must(question => !string.IsNullOrWhiteSpace(question) && question.Trim().Length >= MinQuestionLength)
            .WithMessage($"Soru en az {MinQuestionLength} karakter olmalıdır.")
            .MaximumLength(MaxQuestionLength)
            .WithMessage($"Soru en fazla {MaxQuestionLength} karakter olabilir.");

        RuleFor(x => x.Company)
            .MaximumLength(MaxCompanyLength)
            .WithMessage($"Firma en fazla {MaxCompanyLength} karakter olabilir.");
    }
}
