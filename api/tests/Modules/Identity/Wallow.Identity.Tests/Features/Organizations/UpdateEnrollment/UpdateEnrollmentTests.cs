using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Kernel.Domain;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class UpdateEnrollmentTests
{
    [Fact]
    public async Task UpdateEnrollment_SetsApprovalRecipientAndRoleWithoutChangingSecurity()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await org.SeedSettingsAsync(ct);
        WallowRole role = new() { Id = Guid.NewGuid(), Name = "reader", NormalizedName = "READER", TenantId = org.Id };
        org.Db.Roles.Add(role);
        await org.Db.SaveChangesAsync(ct);
        UpdateOrganizationEnrollmentRequest request = new(EnrollmentPolicy.RequestApproval, "join@example.test", role.Id);

        ActionResult result = await org.Controller.UpdateEnrollment(org.Id, request, ct);

        result.Should().BeOfType<NoContentResult>();
        OrganizationSettings saved = await org.Db.OrganizationSettings.AsNoTracking().SingleAsync(ct);
        saved.EnrollmentPolicy.Should().Be(EnrollmentPolicy.RequestApproval);
        saved.AccessRequestEmail.Should().Be("join@example.test");
        saved.DefaultRoleId.Should().Be(role.Id);
        saved.UpdatedBy.Should().Be(org.Actor);
        saved.RequireMfa.Should().BeTrue();
        saved.AllowPasswordlessLogin.Should().BeTrue();
        saved.MfaGracePeriodDays.Should().Be(14);
    }

    [Fact]
    public async Task UpdateEnrollment_UnknownRole_RefusesBeforeCreatingSettings()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        UpdateOrganizationEnrollmentRequest request = new(EnrollmentPolicy.Open, null, Guid.NewGuid());

        Func<Task> update = () => org.Controller.UpdateEnrollment(org.Id, request, ct);

        (await update.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(IdentityErrors.RoleNotFound.Code);
        (await org.Db.OrganizationSettings.AnyAsync(ct)).Should().BeFalse();
    }
}
