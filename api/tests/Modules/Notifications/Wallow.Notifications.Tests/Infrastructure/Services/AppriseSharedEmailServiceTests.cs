using System.Net;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public sealed class AppriseSharedEmailServiceTests : IDisposable
{
    private const string Address = "Guest+Case@example.org";
    private const string Subject = "Private subject";
    private const string Body = "<p>Private HTML</p>";
    private const string Sender = "reports@example.org";
    private readonly ManagedEmailOptions _settings = new() { SharedEnabled = true, DispatchEnabled = true };
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly Capture _capture = new();
    private readonly HttpClient _http;
    private readonly AppriseSharedEmailService _service;

    public AppriseSharedEmailServiceTests()
    {
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Production");
        IOptionsMonitor<ManagedEmailOptions> options = Substitute.For<IOptionsMonitor<ManagedEmailOptions>>();
        options.CurrentValue.Returns(_settings);
        _tenant.IsResolved.Returns(true);
        _tenant.TenantId.Returns(TenantId.New());
        _settings.Routes.Add(Route("default"));
        _settings.Routes.Add(Route(Sender));
        EmailRoutes routes = new(options, environment);
        _http = new HttpClient(_capture, disposeHandler: false);
        _service = new AppriseSharedEmailService(_tenant, options, routes,
            new AppriseEmailAdapter(new AppriseClient(_http, TimeProvider.System), routes));
    }

    private EmailRoute Route(string profile) => new()
    {
        TenantId = _tenant.TenantId.Value,
        Purpose = "SharedEmail",
        SenderProfile = profile,
        Policy = EmailPolicy.Required,
        Enabled = true,
        Revision = "one",
        Origin = "https://apprise.example.org",
        ConfigurationKey = profile == Sender ? "reports" : "default",
        Username = "shared",
        Password = "fixture",
        Tag = "email"
    };

    [Fact]
    public async Task Attachment_HasOneRecipientAndUsesTheEnrolledSenderRoute()
    {
        byte[] file = [0, 1, 2, 255];
        _capture.OnPost = () => Array.Clear(file);
        await _service.SendWithAttachmentAsync(Address, Sender, Subject, Body, file, "original.bin",
            cancellationToken: TestContext.Current.CancellationToken);

        _capture.Posts.Should().Be(1);
        _capture.Path.Should().Be("/notify/reports");
        _capture.Title.Should().Be(Subject);
        _capture.Multipart.Should().ContainKey("attach");
        _capture.Multipart["attach"].Should().Equal(0, 1, 2, 255);
        Encoding.UTF8.GetString(_capture.Multipart["template[recipient]"]).Should().Be(Address);
        _capture.Multipart.Keys.Should().BeEquivalentTo(["tag", "format", "body", "attach", "template[recipient]"]);
    }

    [Theory]
    [InlineData("url", "https://example.org/file.pdf", "application/pdf")]
    [InlineData("path", "../invoice.bin", "application/octet-stream")]
    [InlineData("missing", "", "application/pdf")]
    [InlineData("control", "invoice\r\n.pdf", "application/pdf")]
    [InlineData("malformed", "invoice.pdf", "application/pdf\r\nBCC:other@example.org")]
    [InlineData("non-ascii", "invoice.pdf", "application/x-\u212A")]
    [InlineData("inferred", "invoice.pdf", "application/octet-stream")]
    [InlineData("large", "invoice.pdf", "application/pdf")]
    [InlineData("missing-bytes", "invoice.pdf", "application/pdf")]
    [InlineData("long", "invoice.pdf", "application/pdf")]
    [InlineData("title-injection", "invoice.pdf", "application/pdf")]
    [InlineData("title-break", "invoice.pdf", "application/pdf")]
    [InlineData("body-limit", "invoice.pdf", "application/pdf")]
    public async Task InvalidAttachment_FailsBeforePostingWithoutSendingBodyOnly(string scenario, string filename, string mime)
    {
        byte[] bytes = scenario switch
        {
            "large" => new byte[10 * 1024 * 1024 + 1],
            "missing-bytes" => null!,
            _ => [42]
        };
        string title = scenario switch
        {
            "long" => new string('x', 501),
            "title-injection" => "Title\r\nX-Apprise-Tag: all",
            "title-break" => "Title\u2028X-Apprise-Tag: all",
            _ => Subject
        };
        string body = scenario == "body-limit" ? new string('x', 32769) : Body;
        Func<Task> send = () => _service.SendWithAttachmentAsync(Address, null, title, body,
            bytes, filename, mime, TestContext.Current.CancellationToken);

        (await send.Should().ThrowAsync<EmailSubmissionException>()).Which.AcceptanceUnknown.Should().BeFalse();
        _capture.Posts.Should().Be(0);
    }

    [Theory]
    [InlineData("paused")]
    [InlineData("disabled")]
    [InlineData("disabled-route")]
    [InlineData("unknown-sender")]
    [InlineData("conflicting-routes")]
    [InlineData("wrong-tenant")]
    [InlineData("unresolved")]
    [InlineData("list")]
    public async Task UnenrolledOrDisabledDelivery_NeverSubstitutesAnotherRoute(string scenario)
    {
        _settings.SharedEnabled = scenario != "disabled";
        _settings.DispatchEnabled = scenario != "paused";
        _settings.Routes[0].Enabled = scenario != "disabled-route";
        if (scenario == "conflicting-routes")
        {
            _settings.Routes.Add(Route("default"));
        }
        if (scenario == "wrong-tenant")
        {
            _tenant.TenantId.Returns(TenantId.New());
        }
        _tenant.IsResolved.Returns(scenario != "unresolved");
        string? sender = scenario == "unknown-sender" ? "unknown@example.org" : null;
        string recipient = scenario == "list" ? $"{Address},other@example.org" : Address;
        Func<Task> send = () => _service.SendAsync(recipient, sender, Subject, Body, TestContext.Current.CancellationToken);
        await send.Should().ThrowAsync<EmailSubmissionException>();
        _capture.Posts.Should().Be(0);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, false)]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    public async Task FailedSubmission_IsSanitizedAndNeverRetried(HttpStatusCode status, bool unknown)
    {
        _capture.Status = status;
        Func<Task> send = () => _service.SendAsync(Address, null, Subject, Body, TestContext.Current.CancellationToken);
        EmailSubmissionException problem = (await send.Should().ThrowAsync<EmailSubmissionException>()).Which;
        problem.AcceptanceUnknown.Should().Be(unknown);
        problem.ToString().Should().NotContain(Address).And.NotContain(Subject).And.NotContain(Body);
        _capture.Posts.Should().Be(1);
    }

    private sealed class Capture : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public Action? OnPost { get; set; }
        public int Posts { get; private set; }
        public string? Path { get; private set; }
        public string? Title { get; private set; }
        public Dictionary<string, byte[]> Multipart { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Posts++;
            OnPost?.Invoke();
            if (Status == HttpStatusCode.RequestTimeout)
            {
                throw new TaskCanceledException(Body);
            }

            Path = request.RequestUri!.AbsolutePath;
            if (request.Content is MultipartFormDataContent form)
            {
                request.Content.Headers.ContentLength.Should().BeGreaterThan(0);
                Title = request.Headers.GetValues("X-Apprise-Title").Single();
                foreach (HttpContent item in form)
                {
                    Multipart.Add(item.Headers.ContentDisposition!.Name!.Trim('"'), await item.ReadAsByteArrayAsync(cancellationToken));
                }
            }

            return new HttpResponseMessage(Status)
            {
                Content = new StringContent("""{"error":null,"details":[]}""", Encoding.UTF8, "application/json")
            };
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _capture.Dispose();
    }
}
