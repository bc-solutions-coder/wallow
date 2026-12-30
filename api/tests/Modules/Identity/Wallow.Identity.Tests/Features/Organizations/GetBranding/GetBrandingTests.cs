using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Responses;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class GetBrandingTests
{
    [Fact]
    public async Task GetBranding_ProjectsLogoAndColorsWithoutADisplayName()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await org.SeedBrandingAsync(ct);

        ActionResult<OrganizationBrandingResponse> result = await org.Controller.GetBranding(org.Id, ct);

        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(
            new OrganizationBrandingResponse(null, "/old.svg", "#111111", "#222222"));
    }

    [Fact]
    public async Task GetBranding_NoRow_ReturnsNotFound()
    {
        using OrganizationActions org = new();

        ActionResult<OrganizationBrandingResponse> result = await org.Controller.GetBranding(
            org.Id, TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<NotFoundResult>();
    }
}
