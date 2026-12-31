using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

[Trait("Category", "E2E")]
[Trait("Fixture", "ManagedSms")]
public sealed class ManagedSmsJourneyTests
{
    public static bool IsFixture => Environment.GetEnvironmentVariable("WALLOW_MANAGED_SMS_FIXTURE") == "1";

    private sealed record Capture(string To, string From, string Body);

    [Fact(Skip = "Requires scripts/test-apprise-sms.sh", SkipUnless = nameof(IsFixture))]
    public async Task Gateway_PreservesOneDestinationAndBody_AndNeverRepeatsAmbiguousWork()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using SmsFixture fixture = new(postgres: true);
        await using NotificationsDbContext db = fixture.Open();
        await db.Database.MigrateAsync(ct);
        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        AppriseSmsAdapter adapter = scope.ServiceProvider.GetRequiredService<AppriseSmsAdapter>();
        using SocketsHttpHandler handler = new() { UseProxy = false };
        using HttpClient observer = new(handler, disposeHandler: false) { BaseAddress = new Uri(fixture.Route.Origin) };
        string revision = fixture.Route.Fingerprint();
        string from = fixture.Route.From;
        UserRegisteredEvent registration = fixture.Registration;
        List<Capture> expected = [];

        foreach (string invalid in new[] { "+1234567", "+12345678", "+123456789", "+123456789012345", "+0123456789",
            "12025550123", "+12025550123\n", "+1202555012١", "+1 2025550123", "+12025550123,+12025550124", from })
        {
            (await adapter.SendAsync(fixture.Tenant, revision, invalid, "Test", ct)).Status.Should().Be(DeliveryStatus.Failed);
        }
        foreach (string invalid in new[] { "", "Test ", "Test\n", "a\0b", "Test\u001f", new string('A', 1601) })
        {
            (await adapter.SendAsync(fixture.Tenant, revision, SmsFixture.Number, invalid, ct)).Status.Should().Be(DeliveryStatus.Failed);
        }

        await fixture.SubmitAsync(registration);
        (await fixture.RunAsync(registration)).Status.Should().Be(DeliveryStatus.Suppressed);
        await fixture.ConsentAsync();
        await fixture.SubmitAsync(registration);
        (await fixture.RunAsync(registration)).Attempts.Should().Be(0);
        (await observer.GetFromJsonAsync<int>("/__attempts", ct)).Should().Be(0);

        for (int digits = 10; digits <= 14; digits++)
        {
            string to = "+49301234567890"[..(digits + 1)];
            string body = digits switch
            {
                10 => new string('A', 1600),
                11 => new string('界', 1600),
                12 => "Héllo 👋\nTest & + = ^",
                _ => $"Exact {digits}"
            };
            (await adapter.SendAsync(fixture.Tenant, revision, to, body, ct)).Status.Should().Be(DeliveryStatus.Accepted);
            expected.Add(new(to, from, body));
        }

        fixture.Route.DailySegmentLimit = 1;
        UserRegisteredEvent first = registration with { EventId = Guid.NewGuid() };
        await Task.WhenAll(fixture.SubmitAsync(first), fixture.SubmitAsync(first));
        WelcomeSms queued = await db.WelcomeSms.SingleAsync(m => m.EventId == first.EventId, ct);
        queued.ProtectedPayload.Should().NotBeNullOrEmpty().And.NotContain(SmsFixture.Number);
        await Task.WhenAll(fixture.Worker.RunOnceAsync(ct), fixture.Worker.RunOnceAsync(ct));
        await fixture.SubmitAsync(first with { PhoneNumber = "+12025550125" });
        WelcomeSms accepted = await fixture.RunAsync(first);
        accepted.Status.Should().Be(DeliveryStatus.Accepted);
        accepted.Attempts.Should().Be(1);
        accepted.ProtectedPayload.Should().BeNull();
        expected.Add(new(SmsFixture.Number, from, SmsFixture.Welcome));

        UserRegisteredEvent overBudget = first with { EventId = Guid.NewGuid() };
        await fixture.SubmitAsync(overBudget);
        (await fixture.RunAsync(overBudget)).Reason.Should().Be("daily-segment-limit");
        (await db.SmsBudgets.SingleAsync(ct)).Reserved.Should().Be(1);

        fixture.Route.DailySegmentLimit = 60;
        const string throttled = "+12025550199";
        db.SmsPreferences.Remove(await db.SmsPreferences.SingleAsync(ct));
        await db.SaveChangesAsync(ct);
        await fixture.ConsentAsync(number: throttled);
        UserRegisteredEvent uncertain = first with { PhoneNumber = throttled, EventId = Guid.NewGuid() };
        await fixture.SubmitAsync(uncertain);
        (await fixture.RunAsync(uncertain)).Status.Should().Be(DeliveryStatus.Unknown);
        await fixture.SubmitAsync(uncertain);
        expected.Add(new(throttled, from, SmsFixture.Welcome));

        UserRegisteredEvent revoked = uncertain with { EventId = Guid.NewGuid() };
        await fixture.SubmitAsync(revoked);
        await fixture.DisableAsync("*");
        fixture.Now = fixture.Now.AddMinutes(10);
        using SmsDispatchWorker restarted = ActivatorUtilities.CreateInstance<SmsDispatchWorker>(fixture.Services);
        await restarted.RunOnceAsync(ct);
        (await fixture.RunAsync(revoked)).Status.Should().Be(DeliveryStatus.Suppressed);
        (await fixture.RunAsync(uncertain)).Attempts.Should().Be(1);

        (await observer.GetFromJsonAsync<int>("/__attempts", ct)).Should().Be(expected.Count);
        Capture[]? actual = await observer.GetFromJsonAsync<Capture[]>("/__sms", ct);
        actual.Should().Equal(expected);
        (await db.SmsMessages.AnyAsync(ct)).Should().BeFalse();
        Func<Task> downgrade = () => db.Database.MigrateAsync("20261231213208_PlatformIdentityMail", ct);
        await downgrade.Should().ThrowAsync<PostgresException>().WithMessage("*Keep welcome SMS receipts*");
    }
}
