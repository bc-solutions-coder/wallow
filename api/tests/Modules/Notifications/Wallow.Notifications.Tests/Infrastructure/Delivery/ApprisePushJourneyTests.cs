using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

[Trait("Category", "E2E")]
[Trait("Fixture", "ManagedPush")]
public sealed class ApprisePushJourneyTests
{
    public static bool IsFixture => Environment.GetEnvironmentVariable("WALLOW_MANAGED_PUSH_FIXTURE") == "1";

    private sealed record Message(string Target, string Token, string Title, string Body);
    private sealed record Observation(int Attempts, string[] Oauth, Message[] Messages, int Errors);

    [Fact(Skip = "Requires scripts/test-apprise-push.sh", SkipUnless = nameof(IsFixture))]
    public async Task Gateway_BindsOAuthAndGorushToTheRevision_AndNeverRetriesProviderFailures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SocketsHttpHandler handler = new() { UseProxy = false, AllowAutoRedirect = false };
        using HttpClient http = new(handler, disposeHandler: false) { BaseAddress = new Uri("http://apprise:8000") };
        ApprisePushAdapter adapter = new(new AppriseClient(http, TimeProvider.System));
        PushRoute firebase = ApprisePushAdapterTests.Route(PushPlatform.Fcm);
        PushRoute other = ApprisePushAdapterTests.Route(PushPlatform.Fcm, true);
        PushRoute sandbox = ApprisePushAdapterTests.Route(PushPlatform.Apns);
        PushRoute production = ApprisePushAdapterTests.Route(PushPlatform.Apns, true);
        List<Message> expected = [];
        const string title = "Héllo 👋";
        string body = "Exact\r\n¡! <script> % & :smile: " + new string('x', 1027);
        UserId user = new(Guid.NewGuid());
        string password = Environment.GetEnvironmentVariable("APPRISE_TEST_SENDER_PASSWORD")!;

        async Task SendAsync(PushRoute route, string token, DeliveryStatus status, PushRoute? login = null)
        {
            route.Password = password + (login ?? route).ConfigurationKey;
            TenantId tenant = new(route.TenantId);
            DeviceRegistration device = DeviceRegistration.Register(user, tenant, route.Platform, token, DateTimeOffset.UtcNow);
            PushMessage message = PushMessage.Create(tenant, user, title, body, TimeProvider.System);
            TransportResult result = await adapter.SendAsync(route, device, message, ct);
            result.Status.Should().Be(status);
            device.IsActive.Should().BeTrue();
            if (status is DeliveryStatus.Accepted or DeliveryStatus.Unknown)
            {
                string target = route.Platform == PushPlatform.Fcm ? route.ProjectId : route.Environment;
                expected.Add(new(target, token, title, body));
            }
        }

        await SendAsync(firebase, "#broadcast", DeliveryStatus.Failed);
        await SendAsync(firebase, "one:two,three:four", DeliveryStatus.Failed);
        await SendAsync(sandbox, "one:two", DeliveryStatus.Failed);
        (await http.GetFromJsonAsync<Observation>("/__push", ct))!.Attempts.Should().Be(0);

        await SendAsync(firebase, "test:swap", DeliveryStatus.Blocked, other);
        await SendAsync(firebase, "one:" + new string('A', 1021), DeliveryStatus.Failed);
        await SendAsync(firebase, "one:" + new string('A', 1020), DeliveryStatus.Accepted);
        await SendAsync(other, "two:BBB-2", DeliveryStatus.Accepted);
        await SendAsync(firebase, "three:CCC_3", DeliveryStatus.Accepted);
        await SendAsync(firebase, "rejected:404", DeliveryStatus.Unknown);
        await SendAsync(firebase, "throttled:429", DeliveryStatus.Unknown);
        await SendAsync(sandbox, new string('a', 64), DeliveryStatus.Accepted);
        await SendAsync(production, new string('b', 64), DeliveryStatus.Accepted);
        await SendAsync(production, new string('f', 64), DeliveryStatus.Unknown);

        Observation capture = (await http.GetFromJsonAsync<Observation>("/__push", ct))!;
        capture.Errors.Should().Be(0);
        capture.Attempts.Should().Be(expected.Count + 1);
        capture.Oauth.Should().Equal("wallow-lab", "other-lab", "wallow-lab", "wallow-lab", "wallow-lab");
        capture.Messages.Should().Equal(expected);
    }
}
