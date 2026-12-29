using Microsoft.Extensions.Options;

namespace ZabanLab.Infrastructure.Options;

/// <summary>
/// Fails host startup when analysis worker settings are unsafe. A single document call
/// fits inside one AI processing timeout (retries share that deadline), so the lease
/// must exceed it by a safety margin; otherwise another worker could reclaim a run
/// while the first worker is still waiting for a response.
/// </summary>
public sealed class AnalysisWorkerOptionsValidator : IValidateOptions<AnalysisWorkerOptions>
{
    public const int LeaseSafetyMarginSeconds = 5;

    private readonly IOptions<AiServiceOptions> _aiOptions;

    public AnalysisWorkerOptionsValidator(IOptions<AiServiceOptions> aiOptions)
    {
        _aiOptions = aiOptions;
    }

    public ValidateOptionsResult Validate(string? name, AnalysisWorkerOptions options)
    {
        if (options is null)
        {
            return ValidateOptionsResult.Fail("AnalysisWorker options are missing.");
        }

        if (options.PollIntervalMilliseconds < 10)
        {
            return ValidateOptionsResult.Fail(
                "AnalysisWorker:PollIntervalMilliseconds must be at least 10.");
        }

        if (options.ChunkSize is < 1 or > 100)
        {
            return ValidateOptionsResult.Fail(
                "AnalysisWorker:ChunkSize must be between 1 and 100.");
        }

        if (options.LeaseSeconds < 5)
        {
            return ValidateOptionsResult.Fail(
                "AnalysisWorker:LeaseSeconds must be at least 5.");
        }

        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var processingTimeoutSeconds = Math.Max(1, _aiOptions.Value.ProcessingTimeoutSeconds);
        var minimumLeaseSeconds = processingTimeoutSeconds + LeaseSafetyMarginSeconds;

        if (options.LeaseSeconds <= minimumLeaseSeconds)
        {
            return ValidateOptionsResult.Fail(
                $"AnalysisWorker:LeaseSeconds ({options.LeaseSeconds}) must be greater than " +
                $"AiService:ProcessingTimeoutSeconds ({processingTimeoutSeconds}) plus the " +
                $"{LeaseSafetyMarginSeconds}-second safety margin. Use a lease of at least " +
                $"{minimumLeaseSeconds + 1} seconds so another worker cannot reclaim a run " +
                "while an AI call is still running.");
        }

        return ValidateOptionsResult.Success;
    }
}
