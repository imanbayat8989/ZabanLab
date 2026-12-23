namespace ZabanLab.Infrastructure.Options;

/// <summary>
/// Redis is optional. When it is disabled the API uses an in-memory distributed cache,
/// so the code paths for caching exist and are tested without a Redis server.
/// </summary>
public sealed class RedisOptions
{
    public const string SectionName = "Redis";

    public bool Enabled { get; set; }

    public string ConnectionString { get; set; } = "localhost:6379";

    public string InstanceName { get; set; } = "ZabanLab:";

    public int DefaultTtlMinutes { get; set; } = 10;
}
