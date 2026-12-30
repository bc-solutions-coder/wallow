using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Wallow.Identity.Api.Authorization;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Helpers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Configuration;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

/// <summary>
/// Manages organization-owned applications and service accounts. Inaccessible organizations
/// and clients outside the addressed organization return not found.
/// </summary>
[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/organizations/{orgId:guid}/clients")]
[Authorize]
[TypeFilter(typeof(RefusePlatformSuspendedOrganizationFilter))]
[Tags("Organization Clients")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class OrganizationClientsController(
    IOrganizationClientService clients,
    ITenantContext tenantContext,
    IOrganizationAccessPolicy accessPolicy,
    IOptions<ForkBrandingOptions> forkBranding) : ControllerBase
{
    // ModelState keys name request members; the problem contract camelCases each dot segment on the wire.
    private const string RedirectUrisField = nameof(RegisterOrganizationClientRequest.RedirectUris);
    private const string PostLogoutRedirectUrisField = nameof(RegisterOrganizationClientRequest.PostLogoutRedirectUris);
    private const string BackchannelLogoutUriField = nameof(RegisterOrganizationClientRequest.BackchannelLogoutUri);
    private const string ScopesField = nameof(RegisterOrganizationClientRequest.Scopes);
    private const string RefreshTokenLifetimeField = nameof(RegisterOrganizationClientRequest.RefreshTokenLifetime);
    private const string BrandingDisplayNameField =
        nameof(RegisterOrganizationClientRequest.Branding) + "." + nameof(RegisterOrganizationClientBranding.DisplayName);
    private const string BrandingTaglineField =
        nameof(RegisterOrganizationClientRequest.Branding) + "." + nameof(RegisterOrganizationClientBranding.Tagline);

    // Accept the resolved tenant, a global administrator, or a permitted foreign membership.
    private async Task<bool> CanAddressOrganizationAsync(Guid orgId, CancellationToken ct)
    {
        if (orgId == tenantContext.TenantId.Value || User.IsGlobalAdmin())
        {
            return true;
        }

        return Guid.TryParse(User.GetUserId(), out Guid callerId)
            && await accessPolicy.HasPermissionInOrganizationAsync(
                orgId, callerId, PermissionType.OrganizationClientsManage, ct);
    }

    private async Task<ActionResult<OrganizationClientResponse>> TransitionAsync(
        Guid orgId,
        string clientId,
        Func<Guid, string, CancellationToken, Task<OrganizationClientDto?>> transition,
        CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(orgId, ct))
        {
            return NotFound();
        }

        OrganizationClientDto? client = await transition(orgId, clientId, ct);
        return client is null ? NotFound() : Ok(OrganizationClientResponse.From(client));
    }

    /// <summary>
    /// Trims application branding and rejects excessive lengths or reserved platform display names.
    /// Service-account branding is ignored.
    /// </summary>
    private (string? DisplayName, string? Tagline) NormalizeBranding(
        RegisteredClientKind? kind, RegisterOrganizationClientRequest request)
    {
        if (kind != RegisteredClientKind.Application)
        {
            return (null, null);
        }

        string? displayName = TrimmedOrNull(request.Branding?.DisplayName);
        string? tagline = TrimmedOrNull(request.Branding?.Tagline);

        if (displayName is { Length: > 200 })
        {
            ModelState.AddModelError(BrandingDisplayNameField, "Display name must be at most 200 characters.");
        }

        if (tagline is { Length: > 500 })
        {
            ModelState.AddModelError(BrandingTaglineField, "Tagline must be at most 500 characters.");
        }

        string effectiveDisplayName = displayName ?? request.Name?.Trim() ?? string.Empty;
        if (effectiveDisplayName.Length > 0 && forkBranding.Value.IsReservedDisplayName(effectiveDisplayName))
        {
            ModelState.AddModelError(
                BrandingDisplayNameField,
                $"'{forkBranding.Value.AppName}' is reserved for the platform itself.");
        }

        return (displayName, tagline);
    }

    private static string? TrimmedOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private ClientActorContext Actor() => new(
        Guid.Parse(User.GetUserId()!),
        HttpContext.Connection.RemoteIpAddress?.ToString());

    private OrganizationClientRegistrationResponse Reveal(OrganizationClientRegistrationResult result) =>
        new()
        {
            Client = OrganizationClientResponse.From(result.Client),
            ClientSecret = result.ClientSecret,
            Issuer = result.Issuer ?? RequestOrigin(),
            ApiBaseUrl = result.ApiBaseUrl ?? RequestOrigin(),
            Telemetry = result.Telemetry,
        };

    // Use the request origin when the service supplies no configured endpoint.
    private string RequestOrigin() => $"{Request.Scheme}://{Request.Host}";

    /// <summary>
    /// Validates scopes, lifetime, and application URIs, recording field errors.
    /// Service-account URI fields are ignored.
    /// </summary>
    private ClientConfigurationInput? ParseConfiguration(
        RegisteredClientKind kind,
        IReadOnlyList<string> redirectValues,
        IReadOnlyList<string> postLogoutValues,
        string? backchannelValue,
        bool backchannelSessionRequired,
        IReadOnlyList<string> scopes,
        int? refreshTokenLifetime)
    {
        bool valid = true;
        if (scopes.Count == 0)
        {
            valid = false;
            ModelState.AddModelError(ScopesField, "At least one scope is required.");
        }

        if (refreshTokenLifetime is { } lifetime && !ClientRefreshTokenLifetimes.IsInRange(lifetime))
        {
            valid = false;
            ModelState.AddModelError(RefreshTokenLifetimeField, ClientRefreshTokenLifetimes.RangeMessage);
        }

        if (kind == RegisteredClientKind.ServiceAccount)
        {
            // Ignore a valid lifetime for service accounts; range validation still applies.
            return valid ? new ClientConfigurationInput([], [], null, scopes) : null;
        }

        if (redirectValues.Count == 0)
        {
            valid = false;
            ModelState.AddModelError(RedirectUrisField, "At least one redirect URI is required.");
        }

        valid &= TryParseRedirectUris(redirectValues, RedirectUrisField, out List<Uri> redirectUris);
        valid &= TryParseRedirectUris(postLogoutValues, PostLogoutRedirectUrisField, out List<Uri> postLogoutRedirectUris);

        // Organization clients are confidential, so back-channel HTTP is allowed.
        Uri? backchannelLogoutUri = null;
        if (!string.IsNullOrWhiteSpace(backchannelValue)
            && !ClientUriRules.TryParseBackchannelLogoutUri(
                backchannelValue, isConfidential: true, out backchannelLogoutUri))
        {
            valid = false;
            ModelState.AddModelError(BackchannelLogoutUriField, ClientUriRules.BackchannelLogoutUriError);
        }

        return valid
            ? new ClientConfigurationInput(
                redirectUris,
                postLogoutRedirectUris,
                backchannelLogoutUri,
                scopes,
                backchannelSessionRequired,
                refreshTokenLifetime)
            : null;
    }

    private bool TryParseRedirectUris(IReadOnlyList<string> values, string field, out List<Uri> uris)
    {
        uris = new List<Uri>(values.Count);
        bool valid = true;
        foreach (string value in values)
        {
            if (ClientUriRules.TryParseRedirectUri(value, out Uri? uri))
            {
                uris.Add(uri);
            }
            else
            {
                valid = false;
                ModelState.AddModelError(field, $"'{value}': {ClientUriRules.RedirectUriError}");
            }
        }

        return valid;
    }
}
