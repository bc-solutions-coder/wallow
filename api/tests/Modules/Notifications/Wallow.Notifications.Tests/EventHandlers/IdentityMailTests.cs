using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;

namespace Wallow.Notifications.Tests.EventHandlers;

public sealed class IdentityMailTests
{
    private static IdentityMailRenderer Renderer(string auth = "https://auth.example.org")
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AuthUrl"] = auth,
            ["ServiceUrls:WebUrl"] = "https://web.example.org/"
        }).Build();
        return new(new SimpleEmailTemplateService(NullLogger<SimpleEmailTemplateService>.Instance, configuration), configuration);
    }

    [Fact]
    public async Task EveryIdentityHandler_UsesOneOperationAndRendersTheIntendedNotice()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IdentityMailRenderer renderer = Renderer();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        IdentityMailCase[] cases = IdentityMailCase.All(Guid.NewGuid(), now).ToArray();
        cases.Should().HaveCount(15);
        foreach (IdentityMailCase example in cases)
        {
            IdentityMailReceipt receipt = example.Receipt;
            IIdentityMailDelivery delivery = Substitute.For<IIdentityMailDelivery>();
            await example.Receive(delivery, ct);
            await delivery.Received(1).ReceiveAsync((IntegrationEvent)receipt.Event, ct);
            IdentityMail.Matches(receipt, receipt.OperationId, receipt.Purpose, now).Should().BeTrue();
            IdentityMail.Matches(receipt, Guid.NewGuid(), receipt.Purpose, now).Should().BeFalse();
            IdentityMail.Matches(receipt, receipt.OperationId, receipt.Purpose, receipt.ExpiresAt).Should().BeFalse();
            IdentityMail.Matches(receipt with { TenantId = Guid.NewGuid() }, receipt.OperationId, receipt.Purpose, now).Should().BeFalse();
            RenderedMail rendered = await renderer.RenderAsync(receipt, ct);
            rendered.Subject.Should().Be(example.Subject);
            rendered.Body.Should().Contain(example.Text).And.NotContain("<user>").And.NotContain("<Admin>").And.NotContain("<access>");
            rendered.ToString().Should().NotContain(example.Text);
        }
    }

    [Fact]
    public async Task RejectsUntrustedCallbackOrigins()
    {
        IdentityMailReceipt operation = IdentityMailCase.All(Guid.NewGuid(), DateTimeOffset.UtcNow)
            .Single(example => example.Receipt.Purpose == "PasswordResetRequested").Receipt;
        Func<Task> render = () => Renderer("https://different.example.org")
            .RenderAsync(operation, TestContext.Current.CancellationToken);
        await render.Should().ThrowAsync<InvalidOperationException>();
    }
}
