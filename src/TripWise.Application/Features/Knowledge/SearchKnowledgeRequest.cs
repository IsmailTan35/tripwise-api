using FluentValidation;

namespace TripWise.Application.Features.Knowledge;

/// <summary>Body of <c>POST /api/knowledge/search</c>: returns only the chunks found, without generating an answer.</summary>
public sealed class SearchKnowledgeRequest
{
    public string Question { get; set; } = string.Empty;

    public string? Company { get; set; }

    public int? TopK { get; set; }
}

internal sealed class SearchKnowledgeRequestValidator : AbstractValidator<SearchKnowledgeRequest>
{
    public const int MaxTopK = 20;

    public SearchKnowledgeRequestValidator()
    {
        RuleFor(x => x.Question)
            .Must(question => !string.IsNullOrWhiteSpace(question) && question.Trim().Length >= AskKnowledgeRequestValidator.MinQuestionLength)
            .WithMessage($"Soru en az {AskKnowledgeRequestValidator.MinQuestionLength} karakter olmalıdır.")
            .MaximumLength(AskKnowledgeRequestValidator.MaxQuestionLength)
            .WithMessage($"Soru en fazla {AskKnowledgeRequestValidator.MaxQuestionLength} karakter olabilir.");

        RuleFor(x => x.Company)
            .MaximumLength(AskKnowledgeRequestValidator.MaxCompanyLength)
            .WithMessage($"Firma en fazla {AskKnowledgeRequestValidator.MaxCompanyLength} karakter olabilir.");

        RuleFor(x => x.TopK)
            .InclusiveBetween(1, MaxTopK)
            .WithMessage($"topK 1 ile {MaxTopK} arasında olmalıdır.");
    }
}
