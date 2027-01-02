using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>List active members of an administered tenant. Product grants are restricted to the selected product.</summary>
    [HttpGet("tenants/{tenantId:guid}/members")]
    public Task<IReadOnlyList<RosterMember>> ListMembers(Guid tenantId, Guid? productId, string? query, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.MembersAsync(Actor, tenantId, productId, query, ct);
}
