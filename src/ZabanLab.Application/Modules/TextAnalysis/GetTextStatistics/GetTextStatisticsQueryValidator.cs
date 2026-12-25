using FluentValidation;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;

namespace ZabanLab.Application.Modules.TextAnalysis.GetTextStatistics;

public sealed class GetTextStatisticsQueryValidator
    : AbstractValidator<GetTextStatisticsQuery>
{
    public GetTextStatisticsQueryValidator()
    {
        RuleFor(query => query.Text)
            .Must(text => !string.IsNullOrWhiteSpace(text))
            .WithMessage(PersianNlpValidation.TextRequiredMessage)
            .MaximumLength(PersianNlpLimits.MaxTextLength)
            .WithMessage($"Text cannot be longer than {PersianNlpLimits.MaxTextLength} characters.");

        RuleFor(query => query.Options)
            .SetValidator(new PersianNlpOptionsValidator())
            .When(query => query.Options is not null);

        RuleFor(query => query.TopWordsLimit)
            .InclusiveBetween(
                PersianNlpLimits.MinTopWordsLimit,
                PersianNlpLimits.MaxTopWordsLimit)
            .WithMessage(
                $"TopWordsLimit must be between {PersianNlpLimits.MinTopWordsLimit} " +
                $"and {PersianNlpLimits.MaxTopWordsLimit}.");
    }
}
