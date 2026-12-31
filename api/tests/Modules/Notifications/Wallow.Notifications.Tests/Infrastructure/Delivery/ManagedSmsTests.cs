using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Channels.Sms.ValueObjects;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed class ManagedSmsTests
{
    [Theory]
    [InlineData('A', 160, 1)]
    [InlineData('A', 161, 2)]
    [InlineData('A', 305, 3)]
    [InlineData('界', 133, 3)]
    [InlineData('A', 1600, 11)]
    [InlineData('A', 1601, 0)]
    [InlineData('^', 80, 1)]
    [InlineData('€', 81, 2)]
    [InlineData('^', 153, 3)]
    [InlineData('界', 70, 1)]
    [InlineData('界', 71, 2)]
    [InlineData('界', 1600, 25)]
    public void Cost_CountsGsmEscapesAndUnicodeSegments(char character, int length, int expected)
    {
        SmsContent.Segments(new string(character, length)).Should().Be(expected);
    }

    [Fact]
    public void Cost_NeverSplitsSurrogatesOrReplacesInvalidText()
    {
        SmsContent.Segments(string.Concat(Enumerable.Repeat("👋", 67))).Should().Be(3);
        SmsContent.Segments("Test\ud800").Should().Be(0);
    }

    [Theory]
    [InlineData("missing", DeliveryStatus.Suppressed)]
    [InlineData("null", DeliveryStatus.Suppressed)]
    [InlineData("unverified", DeliveryStatus.Suppressed)]
    [InlineData("denied", DeliveryStatus.Suppressed)]
    [InlineData("wrong-number", DeliveryStatus.Suppressed)]
    [InlineData("no-verifier", DeliveryStatus.Suppressed)]
    [InlineData("disabled", DeliveryStatus.Suppressed)]
    [InlineData("disabled-route", DeliveryStatus.Suppressed)]
    [InlineData("expired", DeliveryStatus.Suppressed)]
    [InlineData("wildcard", DeliveryStatus.Suppressed)]
    [InlineData("specific", DeliveryStatus.Suppressed)]
    [InlineData("duplicate-route", DeliveryStatus.Blocked)]
    [InlineData("missing-credential", DeliveryStatus.Blocked)]
    [InlineData("unsafe-origin", DeliveryStatus.Blocked)]
    [InlineData("all", DeliveryStatus.Blocked)]
    [InlineData("receipt-required", DeliveryStatus.Blocked)]
    [InlineData("zero-quota", DeliveryStatus.Blocked)]
    [InlineData("sender", DeliveryStatus.Failed)]
    [InlineData("multiple", DeliveryStatus.Failed)]
    public async Task IneligibleRegistration_LeavesTerminalReceiptWithoutAnySend(string reason, DeliveryStatus expected)
    {
        await using SmsFixture fixture = new(verifier: reason != "no-verifier");
        UserRegisteredEvent registration = fixture.Registration;
        switch (reason)
        {
            case "missing": registration = registration with { PhoneNumber = null }; break;
            case "unverified": fixture.Generation = null; break;
            case "disabled": fixture.Settings.EnqueueEnabled = false; break;
            case "disabled-route": fixture.Route.Enabled = false; break;
            case "expired": fixture.Now = fixture.Now.AddDays(1); break;
            case "wildcard": await fixture.DisableAsync("*"); break;
            case "specific": await fixture.DisableAsync("Welcome"); break;
            case "duplicate-route": fixture.Settings.Routes.Add(fixture.Route); break;
            case "missing-credential": fixture.Route.Username = null!; break;
            case "unsafe-origin": fixture.Route.Origin = "http://apprise:8000"; break;
            case "all": fixture.Route.Tag = "all"; break;
            case "receipt-required": fixture.Route.RequireProviderReceipt = true; break;
            case "zero-quota": fixture.Route.DailySegmentLimit = 0; break;
            case "sender": fixture.Route.From = SmsFixture.Number; break;
            case "multiple": registration = registration with { PhoneNumber = "+12025550111,+12025550122" }; break;
        }
        if (reason != "null")
        {
            await fixture.ConsentAsync(reason != "denied", reason == "wrong-number" ? "+12025550111" : SmsFixture.Number);
        }
        await fixture.SubmitAsync(registration);
        fixture.Settings.EnqueueEnabled = true;
        await fixture.SubmitAsync(fixture.Registration);
        WelcomeSms message = await fixture.RunAsync(registration);
        message.Status.Should().Be(expected);
        message.Reason.Should().NotBeNullOrEmpty();
        message.Attempts.Should().Be(0);
        message.ProtectedPayload.Should().BeNull();
        fixture.Transport.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task VerificationFailureAtIntake_RecordsOnlySafeReasonAndRejectsReplay()
    {
        await using SmsFixture fixture = new();
        await fixture.ConsentAsync();
        fixture.OnVerification = () => throw new IOException(SmsFixture.Number);
        await fixture.SubmitAsync(fixture.Registration);
        fixture.OnVerification = null;
        await fixture.SubmitAsync(fixture.Registration);
        WelcomeSms receipt = await fixture.RunAsync(fixture.Registration);
        receipt.Status.Should().Be(DeliveryStatus.Blocked);
        receipt.Reason.Should().Be("verification-unavailable");
        receipt.ProtectedPayload.Should().BeNull();
        fixture.Transport.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task TenantAndSourceHeadersMustAgreeBeforeReadingOrWriting()
    {
        await using SmsFixture fixture = new();
        await fixture.ConsentAsync();
        UserRegisteredEvent registration = fixture.Registration;
        await fixture.SubmitAsync(registration with { TenantId = Guid.NewGuid() });
        await fixture.SubmitAsync(registration with { TenantId = null });
        await fixture.SubmitAsync(registration with { TenantId = TenantId.Platform.Value });
        await fixture.SubmitAsync(registration with { OccurredAt = fixture.Now.UtcDateTime.AddDays(-31) });
        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(fixture.Tenant);
        IWelcomeSmsQueue queue = scope.ServiceProvider.GetRequiredService<IWelcomeSmsQueue>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await queue.ReceiveAsync(registration, null, ct);
        await queue.ReceiveAsync(registration, Guid.NewGuid(), ct);
        await using NotificationsDbContext db = fixture.Open();
        (await db.WelcomeSms.IgnoreQueryFilters().AnyAsync(ct)).Should().BeFalse();
        fixture.Transport.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("veto", DeliveryStatus.Suppressed)]
    [InlineData("replace", DeliveryStatus.Suppressed)]
    [InlineData("revision", DeliveryStatus.Blocked)]
    [InlineData("expiry", DeliveryStatus.Suppressed)]
    [InlineData("failure", DeliveryStatus.Blocked)]
    [InlineData("lease", DeliveryStatus.Unknown)]
    public async Task RecheckAfterCommit_StopsStaleWork(string reason, DeliveryStatus expected)
    {
        await using SmsFixture fixture = new();
        await fixture.ConsentAsync();
        await fixture.SubmitAsync(fixture.Registration);
        fixture.Observer.AfterAttempt = () =>
        {
            switch (reason)
            {
                case "veto": fixture.OnVerification = () => fixture.DisableAsync("*"); break;
                case "replace": fixture.Generation = Guid.NewGuid(); break;
                case "revision": fixture.Route.Revision = "v2"; break;
                case "failure": fixture.OnVerification = () => throw new IOException("redact me"); break;
                case "lease": fixture.Now = fixture.Now.AddMinutes(2); break;
                case "expiry": fixture.Now = fixture.Now.AddHours(24); break;
            }
        };
        WelcomeSms receipt = await fixture.RunAsync(fixture.Registration);
        receipt.Status.Should().Be(expected);
        receipt.Reason.Should().NotContain("redact me");
        fixture.Transport.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task PausingDuringReservation_RefundsQuotaAndSendsOnceOnResume()
    {
        await using SmsFixture fixture = new();
        fixture.Route.DailySegmentLimit = 1;
        await fixture.ConsentAsync();
        await fixture.SubmitAsync(fixture.Registration);
        fixture.Observer.AfterAttempt = () => fixture.Settings.DispatchEnabled = false;
        (await fixture.RunAsync(fixture.Registration)).Status.Should().Be(DeliveryStatus.Pending);
        fixture.Transport.Requests.Should().BeEmpty();
        fixture.Observer.AfterAttempt = null;
        fixture.Settings.DispatchEnabled = true;
        (await fixture.RunAsync(fixture.Registration)).Status.Should().Be(DeliveryStatus.Accepted);
        await fixture.SubmitAsync(fixture.Registration);
        (await fixture.RunAsync(fixture.Registration)).Attempts.Should().Be(1);
        using JsonDocument json = JsonDocument.Parse(fixture.Transport.Requests.Single());
        JsonElement payload = json.RootElement;
        payload.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["tag", "body", "format", "template"]);
        payload.GetProperty("tag").GetString().Should().Be("sms");
        payload.GetProperty("format").GetString().Should().Be("text");
        payload.GetProperty("body").GetString().Should().Be(SmsFixture.Welcome);
        JsonProperty target = payload.GetProperty("template").EnumerateObject().Single();
        target.Name.Should().Be("phone");
        target.Value.GetString().Should().Be(SmsFixture.Number);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryOnlyConfirmedPreSendThrottleAndHonorItsDelay(bool trusted)
    {
        await using SmsFixture fixture = new();
        await fixture.ConsentAsync();
        fixture.Route.DailySegmentLimit = 1;
        fixture.Route.RejectsBeforeSendOn429 = trusted;
        fixture.Transport.Status = HttpStatusCode.TooManyRequests;
        await fixture.SubmitAsync(fixture.Registration);
        WelcomeSms first = await fixture.RunAsync(fixture.Registration);
        first.Status.Should().Be(trusted ? DeliveryStatus.Pending : DeliveryStatus.Unknown);
        fixture.Now = fixture.Now.AddSeconds(89);
        (await fixture.RunAsync(fixture.Registration)).Attempts.Should().Be(1);
        fixture.Now = fixture.Now.AddSeconds(1);
        (await fixture.RunAsync(fixture.Registration)).Attempts.Should().Be(trusted ? 2 : 1);
        fixture.Now = fixture.Now.AddMinutes(2);
        (await fixture.RunAsync(fixture.Registration)).Status.Should().Be(trusted ? DeliveryStatus.Failed : DeliveryStatus.Unknown);
        fixture.Transport.Requests.Should().HaveCount(trusted ? 3 : 1);
        await using NotificationsDbContext db = fixture.Open();
        (await db.SmsBudgets.SingleAsync(TestContext.Current.CancellationToken)).Reserved.Should().Be(trusted ? 0 : 1);
    }
}
