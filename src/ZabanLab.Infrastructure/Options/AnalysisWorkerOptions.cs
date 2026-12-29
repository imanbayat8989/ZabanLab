namespace ZabanLab.Infrastructure.Options;

/// <summary>
/// Settings for the in-process PostgreSQL-leased analysis worker.
/// </summary>
public sealed class AnalysisWorkerOptions
{
    public const string SectionName = "AnalysisWorker";

    public bool Enabled { get; set; }

    public int PollIntervalMilliseconds { get; set; } = 1000;

    /// <summary>
    /// Lease length. When enabled it must exceed ProcessingTimeoutSeconds plus the
    /// startup validation safety margin; retries share the same processing deadline.
    /// </summary>
    public int LeaseSeconds { get; set; } = 180;

    /// <summary>
    /// Number of documents loaded and processed per page. Keeps memory bounded.
    /// </summary>
    public int ChunkSize { get; set; } = 20;

    /// <summary>
    /// Optional stable worker name. When empty, a unique per-process name is generated.
    /// </summary>
    public string? WorkerId { get; set; }
}
