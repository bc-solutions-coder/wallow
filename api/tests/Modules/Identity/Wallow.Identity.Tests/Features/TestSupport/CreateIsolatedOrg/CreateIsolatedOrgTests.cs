using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Identity.Infrastructure.Services;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class CreateIsolatedOrgTests
{
    [Fact]
    public async Task CreateIsolatedOrg_Development_EnrollsTheCallerAsAdminOfANewMfaTenant()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using IdentityDbContext db = new(options, new EphemeralDataProtectionProvider());
        WallowUser caller = WallowUser.Create("Ada", "Example", "ada@example.test", TimeProvider.System);
        WallowRole admin = new() { Id = Guid.NewGuid(), Name = "admin", NormalizedName = "ADMIN" };
        db.Users.Add(caller);
        db.Roles.Add(admin);
        await db.SaveChangesAsync(ct);
        TestSupportService service = new(db, TimeProvider.System, NullLogger<TestSupportService>.Instance);
        TestSupportController controller = CreateController(service, Environments.Development, caller.Id);
        DateTimeOffset before = DateTimeOffset.UtcNow;

        ActionResult result = await controller.CreateIsolatedOrg(new CreateIsolatedOrgRequest(true, 3), ct);

        object? body = result.Should().BeOfType<OkObjectResult>().Which.Value;
        Guid id = JsonSerializer.SerializeToElement(body).GetProperty("orgId").GetGuid();
        id.Should().NotBeEmpty();
        db.ChangeTracker.Clear();
        Organization org = await db.Organizations.SingleAsync(ct);
        org.Id.Value.Should().Be(id);
        org.TenantId.Value.Should().Be(id);
        Membership membership = await db.Memberships.Include(row => row.Roles).SingleAsync(ct);
        membership.UserId.Should().Be(caller.Id);
        membership.OrganizationId.Should().Be(org.Id);
        membership.RoleIds.Should().Equal(admin.Id);
        OrganizationSettings settings = await db.OrganizationSettings.SingleAsync(ct);
        settings.OrganizationId.Should().Be(org.Id);
        settings.RequireMfa.Should().BeTrue();
        settings.MfaGracePeriodDays.Should().Be(3);
        (await db.Users.SingleAsync(ct)).MfaGraceDeadline.Should().BeOnOrAfter(before.AddDays(3));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public async Task CreateIsolatedOrg_OutsideDevelopment_RefusesBeforeCreatingAnyData(string environment)
    {
        ITestSupportService service = Substitute.For<ITestSupportService>();
        TestSupportController controller = CreateController(service, environment, Guid.NewGuid());

        ActionResult result = await controller.CreateIsolatedOrg(
            new CreateIsolatedOrgRequest(), TestContext.Current.CancellationToken);

        result.Should().BeOfType<NotFoundResult>();
        await service.DidNotReceive().CreateIsolatedOrgAsync(
            Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void CreateIsolatedOrg_RequiresAuthorizationAndStaysOutsideApiExplorer()
    {
        Type controller = typeof(TestSupportController);
        MethodInfo action = controller.GetMethod(nameof(TestSupportController.CreateIsolatedOrg))!;
        controller.GetCustomAttribute<AuthorizeAttribute>().Should().NotBeNull();
        controller.IsDefined(typeof(AllowAnonymousAttribute)).Should().BeFalse();
        action.IsDefined(typeof(AllowAnonymousAttribute)).Should().BeFalse();
        controller.GetCustomAttribute<ApiExplorerSettingsAttribute>()!.IgnoreApi.Should().BeTrue();
        controller.GetCustomAttribute<RouteAttribute>()!.Template.Should().Be("v{version:apiVersion}/identity/test");
        action.GetCustomAttribute<HttpPostAttribute>()!.Template.Should().Be("isolated-org");
    }

    private static TestSupportController CreateController(ITestSupportService service, string environment, Guid caller)
    {
        IHostEnvironment host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(environment);
        return new TestSupportController(service, host)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", caller.ToString())], "test")),
                },
            },
        };
    }
}
