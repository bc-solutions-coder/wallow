using System.Text.Json;
using System.Text.RegularExpressions;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wallow.Branding.Application;
using Wallow.Branding.Application.Interfaces;
using Wallow.Shared.Contracts.Branding.Events;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Storage;
using Wallow.Shared.Kernel.Configuration;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Branding.Api.Controllers;

/// <summary>
/// Manages application branding under an organization-owned client.
/// Ownership comes from <see cref="IOrganizationClientDirectory"/>. Unknown clients,
/// clients owned by another organization and service accounts return 404.
/// </summary>
[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/organizations/{orgId:guid}/clients/{clientId}/branding")]
[Authorize]
[HasPermission(PermissionType.OrganizationClientsManage)]
[Tags("Organization Client Branding")]
[Produces("application/json")]
public partial class OrganizationClientBrandingController(
    IClientBrandingRepository repository,
    IClientBrandingService brandingService,
    IStorageProvider storageProvider,
    IOrganizationClientDirectory clientDirectory,
    ITenantContext tenantContext,
    IOptions<ForkBrandingOptions> forkBranding,
    TimeProvider timeProvider,
    ILogger<OrganizationClientBrandingController> logger) : ControllerBase
{
    private static readonly HashSet<string> _allowedImageTypes = ["image/png", "image/jpeg", "image/webp"];
    private static readonly Dictionary<string, byte[]> _magicBytes = new()
    {
        ["image/png"] = [0x89, 0x50, 0x4E, 0x47],
        ["image/jpeg"] = [0xFF, 0xD8, 0xFF],
        ["image/webp"] = [0x52, 0x49, 0x46, 0x46]
    };
    private const long MaxLogoSize = 2 * 1024 * 1024; // 2MB
    private static readonly string[] _themeModes = ["light", "dark"];
    private static readonly string[] _themeColorKeys = ["primary", "primaryForeground"];
    private static readonly Regex _colorPattern = _colorPatternRegex();

    /// <summary>
    /// The organization's developer application, or null — for a foreign organization, an unknown
    /// client or a service account alike, so every one of them is answered as not found.
    /// </summary>
    private async Task<OrganizationClientInfo?> OwnedApplicationAsync(
        Guid orgId, string clientId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(orgId, ct))
        {
            return null;
        }

        OrganizationClientInfo? client = await clientDirectory.FindAsync(orgId, clientId, ct);
        return client is { Kind: OrganizationClientKind.Application } ? client : null;
    }

    // The caller may address their own tenant; global admins may address any organization.
    // Other organizations require a membership with client-management permission.
    private async Task<bool> CanAddressOrganizationAsync(Guid orgId, CancellationToken ct)
    {
        if (orgId == tenantContext.TenantId.Value || User.IsGlobalAdmin())
        {
            return true;
        }

        return Guid.TryParse(User.GetUserId(), out Guid callerId)
            && await clientDirectory.CanManageClientsAsync(orgId, callerId, ct);
    }

    private Guid ActorId() => Guid.Parse(User.GetUserId()!);

    private ClientBrandingUpdatedEvent UpdatedEvent(string clientId, Guid orgId, Guid actorId, string displayName) =>
        new()
        {
            ClientId = clientId,
            OrganizationId = orgId,
            ActorId = actorId,
            DisplayName = displayName,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
        };

    // A transport error can follow a successful commit. Never infer rollback from an exception
    // or trust the tracked row, which already contains the proposed key in both cases.
    private async Task ReconcileLogosAsync(string clientId, string? previous, string? staged)
    {
        string? committed;
        try
        {
            if (previous is null && staged is null)
            {
                return;
            }

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
            committed = await repository.FindCommittedLogoAsync(clientId, timeout.Token);
        }
        catch (Exception ex)
        {
            // Preserve both files if the primary cannot establish the outcome.
            LogUnknownCommit(logger, ex, clientId, previous, staged);
            return;
        }
        finally
        {
            brandingService.InvalidateCache(clientId);
        }

        if (staged != committed)
        {
            await LogoCleanup.DeleteAsync(storageProvider, staged, logger);
        }

        if (previous != committed && previous != staged)
        {
            await LogoCleanup.DeleteAsync(storageProvider, previous, logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not verify branding commit for {ClientId}, keeping {Previous} and {Staged}")]
    private static partial void LogUnknownCommit(
        ILogger logger, Exception exception, string clientId, string? previous, string? staged);

    private static async Task<string?> ValidateLogoAsync(IFormFile logo)
    {
        if (logo.Length > MaxLogoSize)
        {
            return "Logo must be under 2MB.";
        }

        if (!_allowedImageTypes.Contains(logo.ContentType))
        {
            return "Logo must be PNG, JPEG, or WebP.";
        }

        if (_magicBytes.TryGetValue(logo.ContentType, out byte[]? expected))
        {
            byte[] header = new byte[12];
            await using Stream stream = logo.OpenReadStream();
            int bytesRead = await stream.ReadAsync(header.AsMemory(0, 12));

            if (bytesRead < expected.Length || !header.AsSpan(0, expected.Length).SequenceEqual(expected))
            {
                return "File content does not match the declared content type.";
            }

            if (logo.ContentType == "image/webp")
            {
                byte[] webpMarker = "WEBP"u8.ToArray();
                if (bytesRead < 12 || !header.AsSpan(8, 4).SequenceEqual(webpMarker))
                {
                    return "File content does not match the declared content type.";
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Accepts only light/dark objects with primary/primaryForeground color strings
    /// matching the configured color pattern.
    /// </summary>
    private static bool IsValidThemeJson(string themeJson)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(themeJson);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (JsonProperty mode in root.EnumerateObject())
            {
                if (!_themeModes.Contains(mode.Name) || mode.Value.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                foreach (JsonProperty color in mode.Value.EnumerateObject())
                {
                    if (!_themeColorKeys.Contains(color.Name)
                        || color.Value.ValueKind != JsonValueKind.String
                        || !_colorPattern.IsMatch(color.Value.GetString() ?? string.Empty))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^(oklch\([^)]+\)|#[0-9a-fA-F]{3,8})$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex _colorPatternRegex();
}
