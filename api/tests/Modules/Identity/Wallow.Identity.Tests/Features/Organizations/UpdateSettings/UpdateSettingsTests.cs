using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Identity;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class UpdateSettingsTests
{
    [Fact]
    public async Task UpdateSettings_OmittedValues_ClearMfaAndPasswordlessWithoutChangingEnrollment()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await org.SeedSettingsAsync(ct);
        UpdateOrganizationSettingsRequest request = new(null, null, LoginMethod.All, "admin");

        ActionResult result = await org.Controller.UpdateSettings(org.Id, request, ct);

        result.Should().BeOfType<NoContentResult>();
        OrganizationSettings saved = await org.Db.OrganizationSettings.AsNoTracking().SingleAsync(ct);
        saved.RequireMfa.Should().BeFalse();
        saved.AllowPasswordlessLogin.Should().BeFalse();
        saved.MfaGracePeriodDays.Should().Be(0);
        saved.DefaultRoleId.Should().BeNull();
        saved.UpdatedBy.Should().Be(org.Actor);
        await org.Bus.Received(1).PublishAsync(Arg.Is<OrganizationSettingsUpdatedEvent>(message =>
            message.OrganizationId == org.Id && message.TenantId == org.Id && !message.RequireMfa &&
            !message.AllowPasswordlessLogin && message.MfaGracePeriodDays == 0));
    }

    [Fact]
    public async Task UpdateSettings_PositiveGracePeriod_OnlyUpdatesMembersWithoutMfa()
    {
        using OrganizationActions org = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        WallowUser pending = WallowUser.Create("Ada", "Example", "ada@example.test", org.Clock);
        WallowUser enrolled = WallowUser.Create("Sam", "Example", "sam@example.test", org.Clock);
        enrolled.EnableMfa("totp", "test-secret");
        WallowUser outsider = WallowUser.Create("Pat", "Example", "pat@example.test", org.Clock);
        org.Db.Users.AddRange(pending, enrolled, outsider);
        OrganizationId id = OrganizationId.Create(org.Id);
        org.Db.Memberships.AddRange(Membership.Enroll(pending.Id, id, Guid.NewGuid(), org.Clock),
            Membership.Enroll(enrolled.Id, id, Guid.NewGuid(), org.Clock));
        await org.Db.SaveChangesAsync(ct);
        org.Db.ChangeTracker.Clear();

        ActionResult result = await org.Controller.UpdateSettings(
            org.Id, new UpdateOrganizationSettingsRequest(true, 3, null, null), ct);

        result.Should().BeOfType<NoContentResult>();
        Dictionary<Guid, DateTimeOffset?> deadlines = await org.Db.Users.AsNoTracking()
            .ToDictionaryAsync(user => user.Id, user => user.MfaGraceDeadline, ct);
        deadlines[pending.Id].Should().Be(org.Clock.GetUtcNow().AddDays(3));
        deadlines[enrolled.Id].Should().BeNull();
        deadlines[outsider.Id].Should().BeNull();
    }
}
