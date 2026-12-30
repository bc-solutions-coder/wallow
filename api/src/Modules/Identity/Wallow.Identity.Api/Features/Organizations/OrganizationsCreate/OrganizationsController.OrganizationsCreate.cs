using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Api.Authorization;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Create an organization.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user, without an existing organization or tenant permission. Creates a tenant and
    /// enrolls the caller as an owner with the admin role, then returns the organization ID.
    /// </remarks>
    [HttpPost]
    [Authorize]
    [AllowWithoutOrganization]
    [EnableRateLimiting("registration")]
    public async Task<ActionResult<CreateOrganizationResponse>> Create(
        CreateOrganizationRequest request, CancellationToken ct)
    {
        string? domain = request.Domain?.Trim();
        if (string.IsNullOrEmpty(domain))
        {
            domain = null;
        }
        else
        {
            domain = domain[^1] == '.' ? domain[..^1] : domain;
            string[] labels = domain.Split('.');
            if (domain.Length > 253 || labels.Length < 2 || labels[^1].All(char.IsAsciiDigit) ||
                labels.Any(label => label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-' ||
                    label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
            {
                ModelState.AddModelError(nameof(request.Domain), "Enter a domain such as example.com without a protocol or path.");
                return ValidationProblem(ModelState);
            }

            domain = domain.ToLowerInvariant();
        }

        string? creatorEmail = User.GetEmail();
        Guid creatorUserId = Guid.Parse(User.GetUserId()!);
        Guid orgId = await orgService.CreateOrganizationAsync(request.Name, domain, creatorEmail, creatorUserId, ct);
        return CreatedAtAction(nameof(GetById), new { id = orgId },
            new CreateOrganizationResponse(orgId));
    }
}
