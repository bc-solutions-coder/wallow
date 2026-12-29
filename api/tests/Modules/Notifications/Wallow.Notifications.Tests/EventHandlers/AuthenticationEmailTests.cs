using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class AuthenticationEmailTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly IEmailTemplateService _templates = Substitute.For<IEmailTemplateService>();
    private readonly IConfiguration _configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["ServiceUrls:AuthUrl"] = "https://auth.example.com/" })
        .Build();

    [Fact]
    public async Task MagicLink_EscapesTokenReturnUrlAndClientId()
    {
        MagicLinkRequestedEvent message = new()
        {
            UserId = Guid.NewGuid(),
            Email = "user@test.com",
            Token = "a+b=",
            ReturnUrl = "/dashboard?org=a&tab=b",
            ClientId = "internal/client"
        };
        CancellationToken ct = TestContext.Current.CancellationToken;
        object? model = null;
        _templates.RenderAsync("magiclink", Arg.Do<object>(value => model = value), ct).Returns("Rendered link");

        await MagicLinkRequestedNotificationHandler.Handle(message, _delivery, _templates, _configuration, ct);

        model.Should().BeEquivalentTo(new
        {
            message.Email,
            VerifyUrl = "https://auth.example.com/login?magicLinkToken=a%2Bb%3D&returnUrl=%2Fdashboard%3Forg%3Da%26tab%3Db&client_id=internal%2Fclient"
        });
        await _delivery.Received(1).SendAsync(new EmailDelivery(message.Email, null, "Your Magic Link", "Rendered link"), ct);
    }

    [Fact]
    public async Task OtpCode_SendsRenderedCodeToRequestedAddress()
    {
        OtpCodeRequestedEvent message = new() { UserId = Guid.NewGuid(), Email = "user@test.com", Code = "001234" };
        CancellationToken ct = TestContext.Current.CancellationToken;
        object? model = null;
        _templates.RenderAsync("otpcode", Arg.Do<object>(value => model = value), ct).Returns("Rendered code");

        await OtpCodeRequestedNotificationHandler.Handle(message, _delivery, _templates, ct);

        model.Should().BeEquivalentTo(new { message.Email, message.Code });
        await _delivery.Received(1).SendAsync(new EmailDelivery(message.Email, null, "Your Login Code", "Rendered code"), ct);
    }

    [Fact]
    public async Task Invitation_EscapesTokenAndPreservesExpiry()
    {
        InvitationCreatedEvent message = new()
        {
            InvitationId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "invitee@test.com",
            Token = "a+b&c",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
        };
        CancellationToken ct = TestContext.Current.CancellationToken;
        object? model = null;
        _templates.RenderAsync("invitation", Arg.Do<object>(value => model = value), ct).Returns("Rendered invitation");

        await InvitationCreatedNotificationHandler.Handle(message, _templates, _delivery, _configuration, ct);

        model.Should().BeEquivalentTo(new
        {
            message.Email,
            InvitationUrl = "https://auth.example.com/invitation?token=a%2Bb%26c",
            message.ExpiresAt
        });
        await _delivery.Received(1).SendAsync(
            new EmailDelivery(message.Email, null, "You've Been Invited to Join an Organization", "Rendered invitation"), ct);
    }
}
