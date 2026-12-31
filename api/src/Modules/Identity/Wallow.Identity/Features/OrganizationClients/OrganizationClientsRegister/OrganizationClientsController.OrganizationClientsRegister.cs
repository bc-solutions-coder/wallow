using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Policies.OrganizationClientsRegister;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>
    /// Register an organization client.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationClientsManage. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Creates a confidential
    /// application for authorization code with PKCE and refresh tokens, or a service-account for client credentials.
    /// Applications require redirect URIs; both kinds require scopes and reject platform-only API scopes. Returns the
    /// client secret once, with issuer and API URLs.
    /// </remarks>
    [HttpPost]
    [HasPermission(PermissionType.OrganizationClientsManage)]
    [EnableRateLimiting("registration")]
    [ProducesResponseType(typeof(OrganizationClientRegistrationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrganizationClientRegistrationResponse>> Register(
        Guid orgId,
        [FromBody] RegisterOrganizationClientRequest request,
        CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(orgId, ct))
        {
            return NotFound();
        }

        RegisteredClientKind? kind = OrganizationClientResponse.ParseKind(request.Kind);
        if (kind is null)
        {
            ModelState.AddModelError(
                nameof(request.Kind),
                $"Kind must be '{OrganizationClientResponse.ApplicationKind}' or '{OrganizationClientResponse.ServiceAccountKind}'.");
        }

        ClientRegistrationNames names = ClientRegistrationNames.Evaluate(kind, request.Name,
            request.Branding?.DisplayName, request.Branding?.Tagline, forkBranding.Value);
        if (names.MissingName)
        {
            ModelState.AddModelError(nameof(request.Name), "Name is required.");
        }
        else if (names.LongName)
        {
            ModelState.AddModelError(nameof(request.Name), "Name must be at most 200 characters.");
        }

        if (names.LongDisplayName)
        {
            ModelState.AddModelError(BrandingDisplayNameField, "Display name must be at most 200 characters.");
        }

        if (names.LongTagline)
        {
            ModelState.AddModelError(BrandingTaglineField, "Tagline must be at most 500 characters.");
        }

        if (names.Reserved)
        {
            ModelState.AddModelError(BrandingDisplayNameField,
                $"'{forkBranding.Value.AppName}' is reserved for the platform itself.");
        }

        ClientConfigurationInput? configuration = ParseConfiguration(
            kind ?? RegisteredClientKind.Application,
            request.RedirectUris,
            request.PostLogoutRedirectUris,
            request.BackchannelLogoutUri,
            request.BackchannelLogoutSessionRequired,
            request.Scopes,
            request.RefreshTokenLifetime);
        if (kind is null || configuration is null || !ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        // Registration and its outbox event commit together in the service.
        OrganizationClientRegistrationResult result = await clients.RegisterAsync(
            orgId,
            new RegisterClientInput(kind.Value, names.Name, configuration, names.DisplayName, names.Tagline, request.EnableObservability),
            Actor(),
            ct);

        return CreatedAtAction(nameof(GetById), new { orgId, clientId = result.Client.ClientId }, Reveal(result));
    }
}
