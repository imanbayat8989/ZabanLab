using FluentValidation;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.Contracts;

/// <summary>
/// Validation rules shared by the text-processing commands.
/// </summary>
public static class PersianNlpValidation
{
    public const string TextRequiredMessage = "Text is required.";

    public const string InvalidWhitespaceModeMessage =
        "WhitespaceMode must be 'collapse' or 'preserve'.";

    public const string InvalidDigitPolicyMessage =
        "DigitPolicy must be 'preserve', 'latin', 'persian' or 'arabic'.";
}

/// <summary>
/// Validates normalization options.
/// </summary>
public sealed class PersianNlpOptionsValidator : AbstractValidator<PersianNlpOptions?>
{
    public PersianNlpOptionsValidator()
    {
        RuleFor(options => options!.WhitespaceMode)
            .Must(value => value is "collapse" or "preserve")
            .WithMessage(PersianNlpValidation.InvalidWhitespaceModeMessage);

        RuleFor(options => options!.DigitPolicy)
            .Must(value => value is "preserve" or "latin" or "persian" or "arabic")
            .WithMessage(PersianNlpValidation.InvalidDigitPolicyMessage);
    }
}
