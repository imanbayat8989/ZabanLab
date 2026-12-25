using FluentValidation;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;

namespace ZabanLab.Application.Modules.TextAnalysis.NormalizeText;

public sealed class NormalizeTextCommandValidator : AbstractValidator<NormalizeTextCommand>
{
    public NormalizeTextCommandValidator()
    {
        RuleFor(command => command.Text)
            .Must(text => !string.IsNullOrWhiteSpace(text))
            .WithMessage(PersianNlpValidation.TextRequiredMessage)
            .MaximumLength(PersianNlpLimits.MaxTextLength)
            .WithMessage($"Text cannot be longer than {PersianNlpLimits.MaxTextLength} characters.");

        RuleFor(command => command.Options)
            .SetValidator(new PersianNlpOptionsValidator())
            .When(command => command.Options is not null);
    }
}
