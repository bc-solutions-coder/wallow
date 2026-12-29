using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class OrganizationDeletedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly IEmailTemplateService _templateService = Substitute.For<IEmailTemplateService>();

    public OrganizationDeletedNotificationHandlerTests() =>
        _templateService
            .RenderAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns("<html>rendered</html>");

    [Fact]
    public async Task Handle_SendsOneEmailPerRecipient()
    {
        await Handle(Event(["owner@test.com", "ops@test.com"]));

        CancellationToken ct = TestContext.Current.CancellationToken;
        Received.InOrder(() =>
        {
            _delivery.SendAsync(Arg.Is<EmailDelivery>(request => request.To == "owner@test.com"), ct);
            _delivery.SendAsync(Arg.Is<EmailDelivery>(request => request.To == "ops@test.com"), ct);
        });
    }

    [Fact]
    public async Task Handle_WhenDeliveryThrows_StopsBeforeNextRecipient()
    {
        _delivery.SendAsync(Arg.Any<EmailDelivery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("Save failed")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handle(Event(["owner@test.com", "ops@test.com"])));

        await _delivery.Received(1).SendAsync(
            Arg.Any<EmailDelivery>(), Arg.Any<CancellationToken>());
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
    public async Task Handle_RendersTheDeletionTemplateWithTheOrganizationsName()
    {
        object? model = null;
        _templateService
            .RenderAsync(Arg.Any<string>(), Arg.Do<object>(m => model = m), Arg.Any<CancellationToken>())
            .Returns("<html>rendered</html>");

        await Handle(Event(["owner@test.com"]));

        await _templateService.Received(1).RenderAsync(
            "organizationdeleted", Arg.Any<object>(), Arg.Any<CancellationToken>());
        string? name = model?.GetType().GetProperty("OrganizationName")?.GetValue(model) as string;
        name.Should().Be("Contoso");
    }

    [Fact]
    public async Task Handle_PointsAtTheOrganizationsListFromConfiguredWebUrl()
    {
        object? model = null;
        _templateService
            .RenderAsync(Arg.Any<string>(), Arg.Do<object>(m => model = m), Arg.Any<CancellationToken>())
            .Returns("<html>rendered</html>");

        await Handle(
            Event(["owner@test.com"]),
            new Dictionary<string, string?> { ["ServiceUrls:WebUrl"] = "https://app.example.com/" });

        string? dashboardUrl = model?.GetType().GetProperty("DashboardUrl")?.GetValue(model) as string;
        dashboardUrl.Should().Be("https://app.example.com/dashboard/organizations");
    }

    private static OrganizationDeletedEvent Event(IReadOnlyList<string> recipients) => new()
    {
        OrganizationId = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        OrganizationName = "Contoso",
        ActorId = Guid.NewGuid(),
        RecipientEmails = recipients
    };

    private Task Handle(OrganizationDeletedEvent @event, Dictionary<string, string?>? settings = null) =>
        OrganizationDeletedNotificationHandler.Handle(
            @event,
            _templateService,
            _delivery,
            new ConfigurationBuilder()
                .AddInMemoryCollection(settings ?? [])
                .Build(),
            TestContext.Current.CancellationToken);
}
