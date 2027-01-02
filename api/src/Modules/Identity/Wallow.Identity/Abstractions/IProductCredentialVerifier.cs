using System.Security.Claims;

namespace Wallow.Identity.Application.Interfaces;

/// <summary>Recheck the issued credential and its entire ownership chain before opening a business scope.</summary>
public interface IProductCredentialVerifier
{
    Task<VerifiedProductCredential?> VerifyAsync(ClaimsPrincipal principal, CancellationToken ct);
}

public sealed record VerifiedProductCredential(
    Guid TenantId,
    string TenantName,
    Guid ProductId,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions);
