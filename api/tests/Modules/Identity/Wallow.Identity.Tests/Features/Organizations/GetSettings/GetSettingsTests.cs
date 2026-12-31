using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Domain.Enums;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class GetSettingsTests
{
    [Fact]
    public async Task GetSettings_ReturnsTheTenantSecurityAndEnrollmentPolicy()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await org.SeedSettingsAsync(ct);

        ActionResult<OrganizationSettingsDto> result = await org.Controller.GetSettings(org.Id, ct);

        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(
            new OrganizationSettingsDto(org.Id, true, true, 14, EnrollmentPolicy.InviteOnly, null, null));
    }

    [Fact]
    public async Task GetSettings_MissingRow_ReturnsNotFound()
    {
        using OrganizationActions org = new();

        ActionResult<OrganizationSettingsDto> result = await org.Controller.GetSettings(
            org.Id, TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<NotFoundResult>();
    }
}
