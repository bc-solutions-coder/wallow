using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Domain.Entities;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class UpdateBrandingTests
{
    [Fact]
    public async Task UpdateBranding_PersistsTheLogoAndColorButOnlyEchoesTheDisplayName()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await org.SeedBrandingAsync(ct);
        UpdateOrganizationBrandingRequest request = new("Example", "/new.svg", "#123456");

        ActionResult<OrganizationBrandingResponse> result = await org.Controller.UpdateBranding(org.Id, request, ct);

        OrganizationBrandingResponse expected = new("Example", "/new.svg", "#123456", "#222222");
        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(expected);
        org.Db.ChangeTracker.Clear();
        OrganizationBranding saved = await org.Db.OrganizationBrandings.SingleAsync(ct);
        saved.UpdatedBy.Should().Be(org.Actor);
        ActionResult<OrganizationBrandingResponse> stored = await org.Controller.GetBranding(org.Id, ct);
        stored.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(expected with { DisplayName = null });
    }

    [Fact]
    public async Task UpdateBranding_ForeignOrganization_DoesNotCreateBranding()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;

        ActionResult<OrganizationBrandingResponse> result = await org.Controller.UpdateBranding(
            Guid.NewGuid(), new UpdateOrganizationBrandingRequest("Other", null, null), ct);

        result.Result.Should().BeOfType<NotFoundResult>();
        (await org.Db.OrganizationBrandings.IgnoreQueryFilters().AnyAsync(ct)).Should().BeFalse();
    }
}
