using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Wallow.Notifications.Application.Channels.Push.Commands.SendPush;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Persistence.Repositories;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

[Trait("Category", "E2E")]
[Trait("Fixture", "ManagedPush")]
public sealed class PushPersistenceTests
{
    public static bool IsFixture => ApprisePushJourneyTests.IsFixture;

    [Fact(Skip = "Requires scripts/test-apprise-push.sh", SkipUnless = nameof(IsFixture))]
    public async Task Postgres_ReplayReactivationTransferLateRejectionAndConcurrentCompletions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using PushFixture fixture = new(postgres: true);
        await using NotificationsDbContext db = fixture.Open();
        await db.Database.MigrateAsync(ct);
        db.Database.HasPendingModelChanges().Should().BeFalse();
        string[] migrations = db.Database.GetMigrations().ToArray();
        await db.GetService<IMigrator>().MigrateAsync(migrations[^2], ct);
        string apple = new('A', 64);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO notifications.device_registrations (id, tenant_id, user_id, platform, token, is_active, registered_at)
            VALUES ({Guid.NewGuid()}, {fixture.Tenant.Value}, {fixture.User.Value}, 'Apns', {apple}, true, {fixture.Now})
            """, ct);
        await db.Database.MigrateAsync(ct);
        DeviceRegistration canonical = await db.DeviceRegistrations.SingleAsync(ct);
        canonical.Token.Should().Be(apple.ToLowerInvariant());
        canonical.Generation.Should().NotBeEmpty();
        DeviceRegistrationRepository devices = new(db);
        DeviceRegistration alias = DeviceRegistration.Register(UserId.New(), fixture.Tenant, PushPlatform.Apns, apple, fixture.Now);
        (await devices.RegisterAsync(alias, ct)).Should().BeFalse();
        DeviceRegistration refresh = DeviceRegistration.Register(fixture.User, fixture.Tenant, PushPlatform.Apns, apple, fixture.Now.AddMinutes(1));
        (await devices.RegisterAsync(refresh, ct)).Should().BeTrue();
        DeviceRegistration refreshed = await db.DeviceRegistrations.SingleAsync(ct);
        refreshed.Id.Should().Be(canonical.Id);
        refreshed.Generation.Should().NotBe(canonical.Generation);
        refreshed.RegisteredAt.Should().BeAfter(canonical.RegisteredAt);
        refreshed.Deactivate();
        (await devices.SaveDeactivationAsync(refreshed, ct)).Should().BeTrue();


        (await fixture.ActivateAsync()).IsSuccess.Should().BeTrue();
        DeviceRegistration original = fixture.Native();
        (await devices.RegisterAsync(original, ct)).Should().BeTrue();
        (await devices.RegisterAsync(fixture.Native(), ct)).Should().BeTrue();
        (await devices.GetByIdAsync(original.Id, ct))!.Generation.Should().Be(original.Generation);

        SendPushCommand command = fixture.Command;
        Wallow.Shared.Kernel.Results.Result[] results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => fixture.QueueAsync(command)));
        results.Should().OnlyContain(r => r.IsSuccess);
        (await db.PushOperations.CountAsync(ct)).Should().Be(1);
        (await db.PushDeliveries.CountAsync(ct)).Should().Be(1);
        original.Deactivate();
        (await devices.SaveDeactivationAsync(original, ct)).Should().BeTrue();
        (await devices.RegisterAsync(fixture.Native(), ct)).Should().BeTrue();
        DeviceRegistration replacement = (await devices.GetByIdAsync(original.Id, ct))!;
        replacement.Generation.Should().NotBe(original.Generation);
        (await devices.SaveDeactivationAsync(original, ct)).Should().BeFalse();
        await fixture.Worker.RunOnceAsync(ct);
        fixture.Transport.Requests.Should().BeEmpty();
        (await db.PushOperations.SingleAsync(ct)).Outcome.Should().Be(PushOutcome.Suppressed);

        await fixture.QueueAsync(fixture.Command);
        replacement.Deactivate();
        await devices.SaveDeactivationAsync(replacement, ct);
        DeviceRegistration transferred = DeviceRegistration.Register(UserId.New(), fixture.Tenant, PushPlatform.Fcm,
            replacement.Token, fixture.Now);
        (await devices.RegisterAsync(transferred, ct)).Should().BeTrue();
        await fixture.Worker.RunOnceAsync(ct);
        fixture.Transport.Requests.Should().BeEmpty();
        (await devices.GetByIdAsync(transferred.Id, ct))!.IsActive.Should().BeTrue();

        DeviceRegistration browser = await fixture.WebAsync();
        (await devices.RegisterAsync(browser, ct)).Should().BeTrue();
        await fixture.QueueAsync(fixture.Command);
        DeviceRegistration newBrowser = DeviceRegistration.RegisterWebPush(fixture.User, fixture.Tenant,
            browser.Subscription!, browser.SigningKeyId!, fixture.Now);
        fixture.Transport.Response = async _ =>
        {
            browser.Deactivate();
            await devices.SaveDeactivationAsync(browser, ct);
            await devices.RegisterAsync(newBrowser, ct);
            return HttpStatusCode.Gone;
        };
        await fixture.Worker.RunOnceAsync(ct);
        (await devices.GetByIdAsync(newBrowser.Id, ct))!.IsActive.Should().BeTrue();

        // Two overlapping attempts race on the same parent. The Web Push rejection is definitive, the gateway reply ambiguous.
        await devices.RegisterAsync(fixture.Native("second:device"), ct);
        SendPushCommand mixed = fixture.Command;
        await fixture.QueueAsync(mixed);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Transport.Response = async call =>
        {
            if (call == 2)
            {
                entered.SetResult();
            }
            else
            {
                release.TrySetResult();
            }
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            return HttpStatusCode.Gone;
        };
        Task first = fixture.Worker.RunOnceAsync(ct);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await Task.WhenAll(first, fixture.Worker.RunOnceAsync(ct));
        fixture.Transport.Requests.Should().HaveCount(3);
        (await devices.GetByIdAsync(newBrowser.Id, ct))!.IsActive.Should().BeFalse();
        PushOperation completed = await db.PushOperations.SingleAsync(o => o.SourceId == mixed.OperationId, ct);
        completed.Outcome.Should().Be(PushOutcome.Partial);
        completed.ProtectedPayload.Should().BeNull();
        (await db.PushDeliveries.Where(d => d.SourceId == mixed.OperationId).Select(d => d.Status).ToListAsync(ct))
            .Should().BeEquivalentTo([DeliveryStatus.Failed, DeliveryStatus.Unknown]);
        await fixture.QueueAsync(mixed);
        await fixture.Worker.RunOnceAsync(ct);
        fixture.Transport.Requests.Should().HaveCount(3);
    }
}
