namespace Wallow.Identity.Api.Contracts.Requests;

/// <summary>
/// First-run platform operator credentials and the default tenant name.
/// </summary>
public sealed record CreateAdminRequest(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string OrganizationName);
