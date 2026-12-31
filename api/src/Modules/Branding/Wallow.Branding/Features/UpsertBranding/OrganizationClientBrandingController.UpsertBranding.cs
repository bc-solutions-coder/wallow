using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Branding.Api.Contracts.Requests;
using Wallow.Branding.Application;
using Wallow.Branding.Application.DTOs;
using Wallow.Branding.Application.Exceptions;
using Wallow.Branding.Domain.Entities;
using Wallow.Shared.Contracts.Branding.Events;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Branding.Api.Controllers;

public partial class OrganizationClientBrandingController
{
    /// <summary>
    /// Replace an application client's branding.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationClientsManage and access to the owning organization through the current tenant,
    /// global administration, or client-management membership. Returns the saved branding and updates the client
    /// display name used for authentication. Omitting tagline or theme clears it; omitting the logo preserves
    /// it. Invalid names, themes, or image content return a validation error; inaccessible clients and service
    /// accounts return 404.
    /// </remarks>
    /// <param name="request">Replacement display name, optional tagline, and theme JSON. The display name cannot match the platform name; themes accept primary and primaryForeground colors in light and dark modes.</param>
    /// <param name="logo">Optional PNG, JPEG, or WebP image up to 2 MiB. Replaces the existing logo; use the logo deletion endpoint to remove it.</param>
    /// <param name="orgId">Organization that owns the client.</param>
    /// <param name="clientId">Client identifier within the organization.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpPut]
    [EnableRateLimiting("registration")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ClientBrandingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClientBrandingDto>> UpsertBranding(
        Guid orgId,
        string clientId,
        [FromForm] UpsertClientBrandingRequest request,
        IFormFile? logo,
        CancellationToken ct)
    {
        OrganizationClientInfo? client = await OwnedApplicationAsync(orgId, clientId, ct);
        if (client is null)
        {
            return NotFound();
        }

        string displayName = request.DisplayName?.Trim() ?? string.Empty;
        if (displayName.Length == 0)
        {
            ModelState.AddModelError(nameof(request.DisplayName), "Display name is required.");
        }
        else if (displayName.Length > 200)
        {
            ModelState.AddModelError(nameof(request.DisplayName), "Display name must be at most 200 characters.");
        }
        else if (forkBranding.Value.IsReservedDisplayName(displayName))
        {
            ModelState.AddModelError(
                nameof(request.DisplayName),
                $"'{forkBranding.Value.AppName}' is reserved for the platform itself.");
        }

        string? tagline = string.IsNullOrWhiteSpace(request.Tagline) ? null : request.Tagline.Trim();
        if (tagline is { Length: > 500 })
        {
            ModelState.AddModelError(nameof(request.Tagline), "Tagline must be at most 500 characters.");
        }

        string? themeJson = string.IsNullOrWhiteSpace(request.ThemeJson) ? null : request.ThemeJson;
        if (themeJson is not null && !IsValidThemeJson(themeJson))
        {
            ModelState.AddModelError(
                nameof(request.ThemeJson),
                "Theme must be JSON with only 'light' and 'dark' modes, each carrying only " +
                "'primary' and 'primaryForeground' color values.");
        }

        if (logo is not null)
        {
            string? validationError = await ValidateLogoAsync(logo);
            if (validationError is not null)
            {
                ModelState.AddModelError("logo", validationError);
            }
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        Guid actorId = ActorId();

        string? logoStorageKey = null;
        if (logo is not null)
        {
            // Derive storage paths from the owned application and validated image format.
            string extension = logo.ContentType switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/webp" => ".webp",
                _ => throw new InvalidOperationException("Unsupported logo format.")
            };
            logoStorageKey = $"client-logos/{Uri.EscapeDataString(client.ClientId)}/{Guid.NewGuid():N}{extension}";
        }

        ClientBranding? existing = await repository.GetByClientIdAsync(clientId, ct);
        if (logo is not null && logoStorageKey is not null)
        {
            try
            {
                await using Stream stream = logo.OpenReadStream();
                await storageProvider.UploadAsync(stream, logoStorageKey, logo.ContentType, ct);
            }
            catch
            {
                // The provider can write partial bytes before reporting failure.
                await LogoCleanup.DeleteAsync(storageProvider, logoStorageKey, logger);
                throw;
            }
        }

        string? previous = logo is null ? null : existing?.LogoStorageKey;
        string? displaced;
        try
        {
            if (existing is not null)
            {
                ApplyRequest(existing);
            }
            else
            {
                // Registration may still be in progress. Always create under the owning tenant.
                repository.UseTenant(TenantId.Create(orgId));
                repository.Add(ClientBranding.Create(
                    clientId, displayName, tagline, logoStorageKey, themeJson, timeProvider));
            }

            ClientBrandingUpdatedEvent updated = UpdatedEvent(clientId, orgId, actorId, displayName);
            try
            {
                displaced = await repository.SaveChangesAndPublishAsync(updated, ct);
            }
            catch (DuplicateClientBrandingException)
            {
                // The losing insert is detached. Retry once against registration's winning row.
                existing = await repository.GetByClientIdAsync(clientId, ct);
                if (existing is null)
                {
                    await LogoCleanup.DeleteAsync(storageProvider, logoStorageKey, logger);
                    return NotFound();
                }

                previous = logo is null ? null : existing.LogoStorageKey;
                ApplyRequest(existing);
                displaced = await repository.SaveChangesAndPublishAsync(updated, ct);
            }
        }
        catch (ClientBrandingConcurrentlyDeletedException)
        {
            await LogoCleanup.DeleteAsync(storageProvider, logoStorageKey, logger);
            return NotFound();
        }
        catch
        {
            await ReconcileLogosAsync(clientId, previous, logoStorageKey);
            throw;
        }

        brandingService.InvalidateCache(clientId);
        await LogoCleanup.DeleteAsync(storageProvider, displaced, logger);
        ClientBrandingDto? result = await brandingService.GetBrandingAsync(clientId, ct);
        // PostgreSQL jsonb normalizes whitespace and key order. Keep the submitted text
        // in the PUT response, unless the reload found another writer's different theme.
        if (themeJson is not null && result?.ThemeJson is { } savedTheme
            && JsonElement.DeepEquals(JsonElement.Parse(themeJson), JsonElement.Parse(savedTheme)))
        {
            result = result with { ThemeJson = themeJson };
        }

        return Ok(result);

        void ApplyRequest(ClientBranding target) =>
            target.Update(displayName, tagline, logoStorageKey ?? target.LogoStorageKey, themeJson, timeProvider);
    }
}
