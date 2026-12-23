using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.AiModels;

/// <summary>
/// Metadata for a model registered by the Python AI service. Inference does not run here.
/// </summary>
public sealed class AiModel : AuditableEntity
{
    public const int NameMaxLength = 150;
    public const int ProviderMaxLength = 100;
    public const int VersionMaxLength = 50;

    private AiModel()
    {
    }

    private AiModel(string name, string provider, string version)
    {
        Name = name;
        Provider = provider;
        Version = version;
        Status = ModelStatus.Draft;
    }

    public string Name { get; private set; } = string.Empty;

    public string Provider { get; private set; } = string.Empty;

    public string Version { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public ModelStatus Status { get; private set; }

    public bool IsPublic { get; private set; }

    public static AiModel Register(string name, string provider, string version)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException("A model name is required.");
        }

        if (name.Trim().Length > NameMaxLength)
        {
            throw new DomainValidationException($"A model name cannot be longer than {NameMaxLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(provider))
        {
            throw new DomainValidationException("A model provider is required.");
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            throw new DomainValidationException("A model version is required.");
        }

        return new AiModel(name.Trim(), provider.Trim(), version.Trim());
    }

    public void Activate()
    {
        if (Status == ModelStatus.Deprecated)
        {
            throw new DomainException("A deprecated model cannot be activated.");
        }

        Status = ModelStatus.Active;
    }

    public void Deprecate() => Status = ModelStatus.Deprecated;

    public void Publish() => IsPublic = true;

    public void Unpublish() => IsPublic = false;
}
