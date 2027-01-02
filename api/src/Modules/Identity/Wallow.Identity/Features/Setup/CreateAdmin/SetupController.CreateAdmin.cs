using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Application.Queries.IsSetupRequired;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Api.Controllers;

public partial class SetupController
{
    /// <summary>
    /// Initialize the platform operator and default tenant.
    /// </summary>
    /// <remarks>
    /// Anonymous setup creates the operator and default tenant once without granting membership
    /// or access to product data. Returns 409 when the installation has already been initialized
    /// or the supplied account cannot be created.
    /// </remarks>
    [HttpPost("admin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateAdmin(
        [FromBody] CreateAdminRequest request,
        CancellationToken ct)
    {
        bool setupRequired = await messageBus.InvokeAsync<bool>(new IsSetupRequiredQuery(), ct);
        if (!setupRequired)
        {
            return Conflict("Setup has already been completed.");
        }

        BootstrapAdminCommand command = new(
            request.Email,
            request.Password,
            request.FirstName,
            request.LastName,
            request.OrganizationName);

        Result result = await messageBus.InvokeAsync<Result>(command, ct);

        if (result.IsFailure)
        {
            return Conflict(result.Error.Message);
        }

        return NoContent();
    }
}
