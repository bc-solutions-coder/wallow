using System.Security.Cryptography;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Extensions;
using Wallow.Identity.Application.Helpers;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Wallow.Identity.Api.Controllers;

public partial class ClientsController
{
    /// <summary>
    /// Update an OIDC application registration.
    /// </summary>
    /// <remarks>
    /// Requires the AdminAccess permission. Replaces the display name and redirect lists while preserving the client
    /// identifier, secret, and scope permissions. Omitted logout URLs remove those registrations; a null
    /// RefreshTokenLifetime preserves its current value, while an explicit value changes future refresh tokens.
    /// Returns the updated configuration or 404 for an unknown record.
    /// </remarks>
    /// <param name="id">Application record ID returned by client administration, not the public OIDC clientId.</param>
    /// <param name="request">Client configuration fields to update.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpPut("{id}")]
    [HasPermission(PermissionType.AdminAccess)]
    [ProducesResponseType(typeof(ClientResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClientResponse>> Update(
        string id,
        [FromBody] UpdateClientRequest request,
        CancellationToken ct)
    {
        if (!TryParseFrontchannelLogoutUri(request.FrontchannelLogoutUri, out Uri? frontchannelLogoutUri))
        {
            ModelState.AddModelError(
                nameof(request.FrontchannelLogoutUri),
                FrontchannelLogoutUriError);
            return ValidationProblem(ModelState);
        }

        if (!TryParseBackchannelLogoutUri(request.BackchannelLogoutUri, out Uri? backchannelLogoutUri))
        {
            ModelState.AddModelError(
                nameof(request.BackchannelLogoutUri),
                ClientUriRules.BackchannelLogoutUriError);
            return ValidationProblem(ModelState);
        }

        if (!RedirectUrisAreAcceptable(request.RedirectUris, request.PostLogoutRedirectUris))
        {
            return ValidationProblem(ModelState);
        }

        if (!RefreshTokenLifetimeIsAcceptable(request.RefreshTokenLifetime))
        {
            return ValidationProblem(ModelState);
        }

        object? application = await applicationManager.FindByIdAsync(id, ct);
        if (application is null)
        {
            return NotFound();
        }

        OpenIddictApplicationDescriptor descriptor = new();
        await applicationManager.PopulateAsync(descriptor, application, ct);

        descriptor.DisplayName = request.Name;

        // Null preserves the current lifetime; a value affects future refresh tokens.
        if (request.RefreshTokenLifetime is { } updatedLifetime)
        {
            descriptor.SetRefreshTokenLifetime(updatedLifetime);
        }

        // Omitted logout URLs remove their channel registrations.
        descriptor.SetFrontchannelLogoutUri(frontchannelLogoutUri);
        descriptor.SetBackchannelLogoutUri(backchannelLogoutUri);
        descriptor.SetBackchannelLogoutSessionRequired(request.BackchannelLogoutSessionRequired);

        descriptor.RedirectUris.Clear();
        foreach (string uri in request.RedirectUris)
        {
            descriptor.RedirectUris.Add(new Uri(uri));
        }

        descriptor.PostLogoutRedirectUris.Clear();
        foreach (string uri in request.PostLogoutRedirectUris)
        {
            descriptor.PostLogoutRedirectUris.Add(new Uri(uri));
        }

        await applicationManager.UpdateAsync(application, descriptor, ct);

        string? clientId = await applicationManager.GetClientIdAsync(application, ct);

        return Ok(new ClientResponse
        {
            Id = id,
            Name = request.Name,
            ClientId = clientId ?? string.Empty,
            RedirectUris = request.RedirectUris,
            PostLogoutRedirectUris = request.PostLogoutRedirectUris,
            Scopes = ScopesOf(descriptor),
            FrontchannelLogoutUri = frontchannelLogoutUri?.AbsoluteUri,
            BackchannelLogoutUri = backchannelLogoutUri?.AbsoluteUri,
            BackchannelLogoutSessionRequired = request.BackchannelLogoutSessionRequired,
            RefreshTokenLifetime = descriptor.GetRefreshTokenLifetimeSeconds()
        });
    }
}
