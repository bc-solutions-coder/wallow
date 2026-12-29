using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class OrganizationPlatformSuspendedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly IEmailTemplateService _templateService = Substitute.For<IEmailTemplateService>();

    public OrganizationPlatformSuspendedNotificationHandlerTests() =>
        _templateService
            .RenderAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns("<html>rendered</html>");

    [Fact]
    public async Task Handle_SendsOneEmailPerRecipient()
    {
        await Handle(Event(["owner@test.com", "ops@test.com"]));

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request => request.To == "owner@test.com"),
            Arg.Any<CancellationToken>());

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request => request.To == "ops@test.com"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WithNoRecipients_SendsNothingAndDoesNotThrow()
    {
        await Handle(Event([]));

        await _delivery.DidNotReceive().SendAsync(
            Arg.Any<EmailDelivery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_NamesTheOrganizationInTheSubject()
    {
        await Handle(Event(["owner@test.com"]));

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request => request.Subject.Contains("Contoso", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_RendersTheSuspensionTemplateWithTheOperatorsReason()
    {
        object? model = null;
        _templateService
            .RenderAsync(Arg.Any<string>(), Arg.Do<object>(m => model = m), Arg.Any<CancellationToken>())
            .Returns("<html>rendered</html>");

        await Handle(Event(["owner@test.com"]));

        await _templateService.Received(1).RenderAsync(
            "organizationplatformsuspended", Arg.Any<object>(), Arg.Any<CancellationToken>());
        string? reason = model?.GetType().GetProperty("Reason")?.GetValue(model) as string;
        reason.Should().Be("Fraud investigation");
    }

    [Fact]
    public async Task Handle_ComposesTheOrganizationUrlFromConfiguredWebUrl()
    {
        Guid tenantId = Guid.NewGuid();
        object? model = null;
        _templateService
            .RenderAsync(Arg.Any<string>(), Arg.Do<object>(m => model = m), Arg.Any<CancellationToken>())
            .Returns("<html>rendered</html>");

        await Handle(
            Event(["owner@test.com"]) with { TenantId = tenantId, OrganizationId = tenantId },
            new Dictionary<string, string?> { ["ServiceUrls:WebUrl"] = "https://app.example.com/" });

        string? organizationUrl = model?.GetType().GetProperty("OrganizationUrl")?.GetValue(model) as string;
        organizationUrl.Should().Be($"https://app.example.com/dashboard/organizations/{tenantId}");
    }

    private static OrganizationSuspendedByPlatformEvent Event(IReadOnlyList<string> recipients) => new()
    {
        OrganizationId = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        OrganizationName = "Contoso",
        ActorId = Guid.NewGuid(),
        Reason = "Fraud investigation",
        RecipientEmails = recipients
    };

    private Task Handle(OrganizationSuspendedByPlatformEvent @event, Dictionary<string, string?>? settings = null) =>
        OrganizationPlatformSuspendedNotificationHandler.Handle(
            @event,
            _templateService,
            _delivery,
            new ConfigurationBuilder()
                .AddInMemoryCollection(settings ?? [])
                .Build(),
            TestContext.Current.CancellationToken);
}
