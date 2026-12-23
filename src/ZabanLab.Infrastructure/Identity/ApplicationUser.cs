using Microsoft.AspNetCore.Identity;

namespace ZabanLab.Infrastructure.Identity;

/// <summary>
/// ASP.NET Core Identity user. Passwords are hashed by Identity, never stored by us.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public ApplicationUser()
    {
        Id = Guid.CreateVersion7();
        SecurityStamp = Guid.NewGuid().ToString();
    }

    public string? DisplayName { get; set; }

    /// <summary>
    /// False after an administrator deactivates the account. A deactivated user cannot log in.
    /// </summary>
    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
