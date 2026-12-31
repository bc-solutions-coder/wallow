using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// List external sign-in providers.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Returns provider scheme names accepted by external-login for the browser
    /// sign-in flow.
    /// </remarks>
    [HttpGet("external-providers")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetExternalProviders()
    {
        IEnumerable<AuthenticationScheme> schemes = await signInManager.GetExternalAuthenticationSchemesAsync();
        // ExternalLogin looks up providers by scheme name.
        List<string> providers = schemes
            .Select(s => s.Name)
            .ToList();
        return Ok(providers);
    }
}
