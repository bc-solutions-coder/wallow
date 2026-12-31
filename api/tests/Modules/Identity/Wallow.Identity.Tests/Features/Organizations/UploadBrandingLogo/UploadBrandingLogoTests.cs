using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class UploadBrandingLogoTests
{
    [Fact]
    public async Task UploadBrandingLogo_ProposesAPathWithoutReplacingTheStoredLogo()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await org.SeedBrandingAsync(ct);
        using MemoryStream content = new([0x89, 0x50, 0x4E, 0x47]);
        FormFile file = new(content, 0, content.Length, "file", "image.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png",
        };

        ActionResult<object> result = await org.Controller.UploadBrandingLogo(org.Id, file, ct);

        object? body = result.Result.Should().BeOfType<OkObjectResult>().Which.Value;
        JsonSerializer.SerializeToElement(body, JsonSerializerOptions.Web).GetProperty("logoUrl").GetString()
            .Should().Be($"/storage/organizations/{org.Id}/branding/logo/image.png");
        (await org.Db.OrganizationBrandings.SingleAsync(ct)).LogoUrl.Should().Be("/old.svg");
    }

    [Fact]
    public async Task UploadBrandingLogo_ForeignOrganization_RejectsBeforeReadingBytes()
    {
        using OrganizationActions org = new();
        IFormFile file = Substitute.For<IFormFile>();

        ActionResult<object> result = await org.Controller.UploadBrandingLogo(
            Guid.NewGuid(), file, TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<NotFoundResult>();
        file.DidNotReceive().OpenReadStream();
    }
}
