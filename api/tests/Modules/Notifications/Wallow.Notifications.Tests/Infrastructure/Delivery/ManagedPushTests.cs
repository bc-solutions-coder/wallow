using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Notifications.Application.Channels.Push.Commands.SendPush;
using Wallow.Notifications.Application.Channels.Push.Commands.SetTenantPushEnabled;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Domain.Preferences.Entities;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed class ManagedPushTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    [Fact]
    public async Task InvalidTargetsAndMissingProfilesHaveDifferentTerminalOutcomes()
    {
        await using PushFixture fixture = new();
        await fixture.ActivateAsync();
        fixture.Settings.Routes.Clear();
        await fixture.AddAsync(fixture.Native("invalid"), fixture.Native());
        await fixture.QueueAsync(fixture.Command);
        await fixture.Worker.RunOnceAsync(Ct);
        await using NotificationsDbContext db = fixture.Open();
        (await db.PushDeliveries.Select(d => d.Status).ToListAsync(Ct))
            .Should().BeEquivalentTo([DeliveryStatus.Failed, DeliveryStatus.Blocked]);
        (await db.PushOperations.SingleAsync(Ct)).Outcome.Should().Be(PushOutcome.Partial);
        fixture.Transport.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task PauseAfterReservationDoesNotSpendAnAttempt()
    {
        await using PushFixture fixture = new();
        await fixture.ActivateAsync();
        await fixture.AddAsync(fixture.Native());
        await fixture.QueueAsync(fixture.Command);
        fixture.Attempts.AfterAttempt = () => fixture.Settings.DispatchEnabled = false;
        await fixture.Worker.RunOnceAsync(Ct);
        fixture.Transport.Requests.Should().BeEmpty();
        await using NotificationsDbContext db = fixture.Open();
        (await db.PushDeliveries.SingleAsync(Ct)).Attempts.Should().Be(0);
        fixture.Settings.DispatchEnabled = true;
        fixture.Attempts.AfterAttempt = null;
        await fixture.Worker.RunOnceAsync(Ct);
        fixture.Transport.Requests.Should().ContainSingle();
        (await db.PushOperations.SingleAsync(Ct)).Outcome.Should().Be(PushOutcome.Accepted);
    }


    [Fact]
    public async Task OnlyTrustedSelfTestsCanFreezeAnAudience_EvenAnEmptyOne()
    {
        await using PushFixture fixture = new();
        SendPushCommand command = fixture.Command;
        (await fixture.QueueAsync(command with { TenantId = TenantId.New() })).IsFailure.Should().BeTrue();
        (await fixture.QueueAsync(command with { RecipientId = UserId.New() })).IsFailure.Should().BeTrue();
        (await fixture.QueueAsync(command with { NotificationType = "alert" })).IsFailure.Should().BeTrue();
        (await fixture.QueueAsync(command with { NotificationType = "*" })).IsFailure.Should().BeTrue();
        (await fixture.QueueAsync(command)).IsSuccess.Should().BeTrue();
        (await fixture.ActivateAsync()).IsSuccess.Should().BeTrue();
        await fixture.AddAsync(fixture.Native());
        (await fixture.QueueAsync(command)).IsSuccess.Should().BeTrue();
        await fixture.Worker.RunOnceAsync(Ct);
        await using NotificationsDbContext db = fixture.Open();
        (await db.PushOperations.SingleAsync(Ct)).Outcome.Should().Be(PushOutcome.Suppressed);
        (await db.PushDeliveries.AnyAsync(Ct)).Should().BeFalse();
        fixture.Transport.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("*", true)]
    [InlineData("Alert", true)]
    [InlineData("*", false)]
    [InlineData("Alert", false)]
    public async Task OptOutVetoesBothEnqueueAndDispatch(string type, bool before)
    {
        await using PushFixture fixture = new();
        await fixture.ActivateAsync();
        await fixture.AddAsync(fixture.Native());
        await using NotificationsDbContext db = fixture.Open();
        if (!before)
        {
            (await fixture.QueueAsync(fixture.Command)).IsSuccess.Should().BeTrue();
        }
        db.ChannelPreferences.Add(ChannelPreference.Create(fixture.User.Value, ChannelType.Push, type, fixture, false));
        await db.SaveChangesAsync(Ct);
        if (before)
        {
            (await fixture.QueueAsync(fixture.Command)).IsSuccess.Should().BeTrue();
        }
        await fixture.Worker.RunOnceAsync(Ct);
        (await db.PushOperations.SingleAsync(Ct)).Outcome.Should().Be(PushOutcome.Suppressed);
        (await db.PushDeliveries.CountAsync(Ct)).Should().Be(before ? 0 : 1);
        fixture.Transport.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task UnavailableWebKeysReturnConflict_AndDoNotBlockEligibleNativeRecipients()
    {
        await using PushFixture fixture = new();
        await fixture.ActivateAsync();
        DeviceRegistration web = await fixture.WebAsync();
        await fixture.AddAsync(web);
        await fixture.QueueAsync(fixture.Command);
        (await fixture.BoundAsync(sp => sp.GetRequiredService<IWebPushConfiguration>().RetireAsync(web.SigningKeyId!, Ct))).Should().BeTrue();
        SendPushCommand unavailable = fixture.Command;
        Result result = await fixture.QueueAsync(unavailable);
        result.IsFailure.Should().BeTrue();
        await fixture.AddAsync(fixture.Native());
        (await fixture.QueueAsync(unavailable)).IsFailure.Should().BeTrue();
        SendPushCommand mixed = fixture.Command;
        (await fixture.QueueAsync(mixed)).IsSuccess.Should().BeTrue();
        await fixture.AddAsync(fixture.Native("added:later"));
        await using NotificationsDbContext db = fixture.Open();
        (await db.PushOperations.SingleAsync(o => o.SourceId == mixed.OperationId, Ct)).ProtectedPayload!
            .Should().NotContain(mixed.Body);
        await fixture.Worker.RunOnceAsync(Ct);
        fixture.Transport.Requests.Should().ContainSingle().Which.Should().Contain("sample:device");
        (await db.PushOperations.SingleAsync(o => o.SourceId == mixed.OperationId, Ct)).Outcome.Should().Be(PushOutcome.Partial);
        (await db.PushOperations.AnyAsync(o => o.ProtectedPayload != null, Ct)).Should().BeFalse();
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("disabled-and-reenabled")]
    [InlineData("replaced")]
    [InlineData("deleted")]
    [InlineData("drift")]
    [InlineData("removed-member")]
    [InlineData("revoked-after-reservation")]
    [InlineData("expired")]
    public async Task QueuedWorkCannotFollowChangedOrRevokedCredentials(string change)
    {
        await using PushFixture fixture = new();
        (await fixture.ActivateAsync("apprise:mobile:missing")).IsFailure.Should().BeTrue();
        (await fixture.ActivateAsync()).IsSuccess.Should().BeTrue();
        await fixture.AddAsync(fixture.Native());
        await fixture.QueueAsync(fixture.Command);
        await using NotificationsDbContext db = fixture.Open();
        TenantPushConfiguration config = await db.TenantPushConfigurations.AsTracking().SingleAsync(Ct);
        config.EncryptedCredentials.Should().BeEmpty();
        config.ProfileRevision.Should().Be("v1");
        switch (change)
        {
            case "disabled":
                config.Disable(fixture);
                break;
            case "disabled-and-reenabled":
                config.Disable(fixture);
                config.Enable(fixture);
                break;
            case "deleted":
                db.Remove(config);
                break;
            case "replaced":
                config.UpdateCredentials("legacy", fixture);
                break;
            case "removed-member":
                fixture.ActiveMember = false;
                break;
            case "drift":
                fixture.Route.Origin = "https://wrong.example.org";
                break;
            case "revoked-after-reservation":
                fixture.Attempts.AfterAttempt = () => fixture.Route.Enabled = false;
                break;
            case "expired":
                fixture.Now = fixture.Now.AddDays(1);
                break;
        }
        await db.SaveChangesAsync(Ct);
        await fixture.Worker.RunOnceAsync(Ct);
        (await db.PushOperations.SingleAsync(Ct)).Outcome.Should().Be(change == "drift" ? PushOutcome.Blocked : PushOutcome.Suppressed);
        fixture.Transport.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task MissingOrAmbiguousRevisionCannotReplaceOrReactivateTheProfile()
    {
        await using PushFixture fixture = new();
        await fixture.ActivateAsync();
        string original = fixture.Route.Origin;
        fixture.Route.Origin = "https://changed.example.org";
        (await fixture.ActivateAsync()).IsFailure.Should().BeTrue();
        fixture.Route.Origin = original;
        fixture.Settings.Routes.Add(fixture.Route);
        (await fixture.ActivateAsync()).IsFailure.Should().BeTrue();
        (await fixture.ActivateAsync("apprise:mobile:v2")).IsFailure.Should().BeTrue();
        Task<Result> Enable(bool enabled) => fixture.BoundAsync(sp =>
            ActivatorUtilities.CreateInstance<SetTenantPushEnabledHandler>(sp).Handle(new(fixture.Tenant, PushPlatform.Fcm, enabled), Ct));
        (await Enable(false)).IsSuccess.Should().BeTrue();
        (await Enable(true)).IsFailure.Should().BeTrue();
        await using NotificationsDbContext db = fixture.Open();
        TenantPushConfiguration config = await db.TenantPushConfigurations.SingleAsync(Ct);
        config.IsEnabled.Should().BeFalse();
        config.ProfileRevision.Should().Be("v1");
    }

    [Fact]
    public async Task InterruptedAttemptNeverResendsAndAmbiguousFailureDoesNotDeactivate()
    {
        await using PushFixture fixture = new();
        await fixture.ActivateAsync();
        await fixture.AddAsync(fixture.Native(), fixture.Native("another:device"));
        await fixture.QueueAsync(fixture.Command);
        await using NotificationsDbContext db = fixture.Open();
        PushDelivery interrupted = await db.PushDeliveries.AsTracking().FirstAsync(Ct);
        interrupted.Apply(interrupted.Progress.Claim(fixture.Now).BeginAttempt(fixture.Now));
        await db.SaveChangesAsync(Ct);
        fixture.Transport.Response = _ => Task.FromResult(HttpStatusCode.FailedDependency);
        fixture.Now = fixture.Now.AddMinutes(2);
        await fixture.Worker.RunOnceAsync(Ct);
        await fixture.Worker.RunOnceAsync(Ct);
        fixture.Transport.Requests.Should().ContainSingle();
        (await db.PushOperations.SingleAsync(Ct)).Outcome.Should().Be(PushOutcome.Unknown);
        (await db.DeviceRegistrations.AllAsync(d => d.IsActive, Ct)).Should().BeTrue();
    }

    [Fact]
    public async Task WebPushKeepsItsSignerAfterRotation_AndRetriesOnlyAtTheBoundedDeadline()
    {
        await using PushFixture fixture = new();
        await fixture.AddAsync(await fixture.WebAsync());
        await fixture.QueueAsync(fixture.Command);
        await fixture.WebAsync();
        fixture.Transport.Response = _ => Task.FromResult(HttpStatusCode.TooManyRequests);
        await using NotificationsDbContext db = fixture.Open();
        await fixture.Worker.RunOnceAsync(Ct);
        (await db.PushDeliveries.SingleAsync(Ct)).DueAt.Should().Be(fixture.Now.AddSeconds(90));
        fixture.Now = fixture.Now.AddSeconds(89);
        await fixture.Worker.RunOnceAsync(Ct);
        fixture.Transport.Requests.Should().ContainSingle();
        fixture.Now = fixture.Now.AddSeconds(1);
        await fixture.Worker.RunOnceAsync(Ct);
        fixture.Now = fixture.Now.AddSeconds(120);
        await fixture.Worker.RunOnceAsync(Ct);
        fixture.Transport.Requests.Should().HaveCount(3);
        (await db.PushOperations.SingleAsync(Ct)).Outcome.Should().Be(PushOutcome.Failed);
    }
}
