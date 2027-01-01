using System.Net;
using System.Text;
using System.Text.Json;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed class ApprisePushAdapterTests
{
    private const string Firebase = "aaA-1:C_C-c";
    private static readonly string[] _payloadFields = ["tag", "template", "title", "body", "format"];

    internal static PushRoute Route(PushPlatform platform, bool second = false)
    {
        bool firebase = platform == PushPlatform.Fcm;
        PushRoute route = new()
        {
            Platform = platform,
            TenantId = new Guid(firebase && second
                ? "22222222-2222-4222-8222-222222222222"
                : "11111111-1111-4111-8111-111111111111"),
            Profile = "mobile",
            Revision = !firebase && second ? "v2" : "v1",
            Tag = firebase ? "fcm" : "apns",
            ProjectId = firebase ? (second ? "other-lab" : "wallow-lab") : "",
            BundleId = firebase ? "" : "com.wallow.mobile",
            Environment = firebase ? "" : (second ? "production" : "sandbox"),
            Enabled = true,
            Origin = "http://apprise:8000",
            Password = "test-only"
        };
        route.Username = route.ConfigurationKey = ApprisePushAdapter.ConfigurationId(route);
        return route;
    }

    [Fact]
    public void Token_RejectsAlternateTargetsAndPlatformConfusion()
    {
        string apple = new('A', 64);
        ApprisePushAdapter.IsValidToken(PushPlatform.Fcm, Firebase).Should().BeTrue();
        ApprisePushAdapter.IsValidToken(PushPlatform.Apns, apple).Should().BeTrue();
        foreach (string token in new[] { "a:" + new string('a', 1023), "", " ", "a", "x:", ":y", "x:y:z", "#all", "#all:abc", "/topics/all",
            "user@gateway:token", "x:y a:b", "x:y,a:b", "x:y;a:b", "x:y\na:b", "x:y\n", "x:y%2ca:b",
            "a:ü", "a:" + new string('a', 2047), apple })
        {
            ApprisePushAdapter.IsValidToken(PushPlatform.Fcm, token).Should().BeFalse();
        }
        foreach (string token in new[] { "a:" + new string('a', 1023), "", apple + "0", apple[1..], apple[1..] + "g", apple[1..] + "\n",
            apple[1..] + "１", apple + "," + apple, Firebase })
        {
            ApprisePushAdapter.IsValidToken(PushPlatform.Apns, token).Should().BeFalse();
        }
        ApprisePushAdapter.IsValidToken(PushPlatform.WebPush, Firebase).Should().BeFalse();
    }

    [Fact]
    public void Profile_KeyBindsTenantRevisionProjectBundleAndEnvironment()
    {
        PushRoute firebase = Route(PushPlatform.Fcm);
        firebase.ConfigurationKey.Should().Be("wp8965ddf6e8201404f32d628d83bf63ebf829876f");
        ApprisePushAdapter.IsValidProfile(firebase).Should().BeTrue();
        firebase.ProjectId = "other-lab";
        ApprisePushAdapter.IsValidProfile(firebase).Should().BeFalse();
        firebase.ProjectId = "wallow-lab?to=all";
        firebase.Username = firebase.ConfigurationKey = ApprisePushAdapter.ConfigurationId(firebase);
        ApprisePushAdapter.IsValidProfile(firebase).Should().BeFalse();

        PushRoute apple = Route(PushPlatform.Apns);
        apple.ConfigurationKey.Should().Be("wpafe939c2e5bc669ca38768b6e5d43d4d4ced500b");
        ApprisePushAdapter.IsValidProfile(apple).Should().BeTrue();
        foreach (Action<PushRoute> change in new Action<PushRoute>[]
        {
            r => r.TenantId = Guid.NewGuid(), r => r.Profile = "other", r => r.Revision = "v2",
            r => r.BundleId = "com.other.mobile", r => r.Environment = "production",
            r => r.Tag = "all", r => r.Username = firebase.Username, r => r.Platform = PushPlatform.Fcm
        })
        {
            apple = Route(PushPlatform.Apns);
            change(apple);
            ApprisePushAdapter.IsValidProfile(apple).Should().BeFalse();
        }
    }

    [Fact]
    public async Task Adapter_RefusesInactiveForeignOrLossyInputWithoutHttp()
    {
        using Probe handler = new();
        using HttpClient http = new(handler, disposeHandler: false);
        ApprisePushAdapter adapter = new(new AppriseClient(http, TimeProvider.System));
        PushRoute route = Route(PushPlatform.Fcm);
        TenantId tenant = new(route.TenantId);
        UserId user = new(Guid.NewGuid());
        DeviceRegistration device = DeviceRegistration.Register(user, tenant, route.Platform, Firebase, DateTimeOffset.UtcNow);
        PushMessage message = PushMessage.Create(tenant, user, "Title", "Body", TimeProvider.System);
        CancellationToken ct = TestContext.Current.CancellationToken;

        foreach (string invalid in new[] { " Test", "Test ", "Test\ud800", "Test\0", new string('x', 4001),
            new string('界', 1024) })
        {
            PushMessage lossy = PushMessage.Create(tenant, user, "Title", invalid, TimeProvider.System);
            (await adapter.SendAsync(route, device, lossy, ct)).Status.Should().Be(DeliveryStatus.Failed);
        }
        PushMessage wrongUser = PushMessage.Create(tenant, new UserId(Guid.NewGuid()), "Title", "Body", TimeProvider.System);
        (await adapter.SendAsync(route, device, wrongUser, ct)).Status.Should().Be(DeliveryStatus.Blocked);
        (await adapter.SendAsync(Route(PushPlatform.Fcm, true), device, message, ct)).Status.Should().Be(DeliveryStatus.Blocked);
        (await adapter.SendAsync(Route(PushPlatform.Apns), device, message, ct)).Status.Should().Be(DeliveryStatus.Blocked);
        route.Enabled = false;
        (await adapter.SendAsync(route, device, message, ct)).Status.Should().Be(DeliveryStatus.Suppressed);
        route.Enabled = true;
        device.Deactivate();
        (await adapter.SendAsync(route, device, message, ct)).Status.Should().Be(DeliveryStatus.Suppressed);
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Adapter_ExposesOneTemplateArgumentAndSanitizesAmbiguousFeedback()
    {
        using Probe handler = new();
        using HttpClient http = new(handler, disposeHandler: false);
        ApprisePushAdapter adapter = new(new AppriseClient(http, TimeProvider.System));
        PushRoute route = Route(PushPlatform.Fcm);
        TenantId tenant = new(route.TenantId);
        UserId user = new(Guid.NewGuid());
        DeviceRegistration device = DeviceRegistration.Register(user, tenant, route.Platform, Firebase, DateTimeOffset.UtcNow);
        PushMessage message = PushMessage.Create(tenant, user, "Title", "Body", TimeProvider.System);
        TransportResult result = await adapter.SendAsync(route, device, message, TestContext.Current.CancellationToken);

        result.Should().Be(new TransportResult(DeliveryStatus.Unknown, "unconfirmed-response"));
        device.IsActive.Should().BeTrue();
        using JsonDocument json = JsonDocument.Parse(handler.Requests.Single());
        JsonElement payload = json.RootElement;
        payload.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(_payloadFields);
        payload.GetProperty("tag").GetString().Should().Be("fcm");
        payload.GetProperty("format").GetString().Should().Be("text");
        JsonProperty token = payload.GetProperty("template").EnumerateObject().Single();
        token.Name.Should().Be("token");
        token.Value.GetString().Should().Be(Firebase);
    }

    private sealed class Probe : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Method.Should().Be(HttpMethod.Post);
            request.RequestUri!.AbsolutePath.Should().Be("/notify/wp8965ddf6e8201404f32d628d83bf63ebf829876f");
            request.Headers.Authorization!.Scheme.Should().Be("Basic");
            Requests.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.FailedDependency)
            {
                Content = new StringContent($"UNREGISTERED {Firebase} private payload", Encoding.UTF8, "text/plain")
            };
        }
    }
}
