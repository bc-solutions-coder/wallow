using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Branding.Api.Contracts.Requests;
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
            string safeFileName = $"{Guid.NewGuid():N}{Path.GetExtension(Path.GetFileName(logo.FileName))}";
            logoStorageKey = $"client-logos/{clientId}/{safeFileName}";
        }

        ClientBranding? existing = await repository.GetByClientIdAsync(clientId, ct);
        if (existing is not null)
        {
            await ApplyRequestAsync(existing);
        }
        else
        {
            // Create a missing row under the owning organization, including when registration
            // has not finished or the caller belongs to another tenant.
            repository.UseTenant(TenantId.Create(orgId));
            ClientBranding branding = ClientBranding.Create(
                clientId,
                displayName,
                tagline,
                logoStorageKey,
                themeJson,
                timeProvider);
            repository.Add(branding);
        }

        // Upload before saving the new key so a successful save references an uploaded object.
        if (logo is not null && logoStorageKey is not null)
        {
            await using Stream stream = logo.OpenReadStream();
            await storageProvider.UploadAsync(stream, logoStorageKey, logo.ContentType, ct);
        }

        // Save and event commit together through the outbox; a rejected save publishes nothing.
        ClientBrandingUpdatedEvent updated = UpdatedEvent(clientId, orgId, actorId, displayName);
        try
        {
            await repository.SaveChangesAndPublishAsync(updated, ct);
        }
        catch (DuplicateClientBrandingException)
        {
            // A concurrent insert won. The repository detached our insert; apply this PUT
            // to the winning row so explicit branding overrides the registration default.
            ClientBranding? winner = await repository.GetByClientIdAsync(clientId, ct);
            if (winner is null)
            {
                return await VanishedAsync();
            }

            await ApplyRequestAsync(winner);
            try
            {
                await repository.SaveChangesAndPublishAsync(updated, ct);
            }
            catch (ClientBrandingConcurrentlyDeletedException)
            {
                return await VanishedAsync();
            }
        }
        brandingService.InvalidateCache(clientId);

        ClientBrandingDto? result = await brandingService.GetBrandingAsync(clientId, ct);
        return Ok(result);

        // Apply identical replacement rules on the initial write and duplicate-insert retry.
        async Task ApplyRequestAsync(ClientBranding target)
        {
            if (logo is not null && !string.IsNullOrEmpty(target.LogoStorageKey))
            {
                await storageProvider.DeleteAsync(target.LogoStorageKey, ct);
            }

            target.Update(
                displayName,
                tagline,
                logo is not null ? logoStorageKey : target.LogoStorageKey,
                themeJson,
                timeProvider);
        }

        // A concurrent deletion leaves no branding row; remove the new upload before 404.
        async Task<ActionResult<ClientBrandingDto>> VanishedAsync()
        {
            if (logoStorageKey is not null)
            {
                await storageProvider.DeleteAsync(logoStorageKey, ct);
            }

            return NotFound();
        }
    }
}
