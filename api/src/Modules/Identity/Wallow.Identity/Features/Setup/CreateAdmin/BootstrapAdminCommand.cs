namespace Wallow.Identity.Application.Commands.BootstrapAdmin;

/// <summary>First-run platform operator credentials and the default tenant's name.</summary>
public sealed record BootstrapAdminCommand(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string OrganizationName);

public interface IBootstrapAdminService
{
    /// <summary>Returns false on a completed installation or a pre-existing account.</summary>
    Task<bool> TryInstallAsync(BootstrapAdminCommand command, CancellationToken ct);
}
