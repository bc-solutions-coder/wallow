using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Preferences.Interfaces;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common;

namespace Wallow.Notifications.Tests.EventHandlers;

public sealed class LegacyIdentityMailTests
{
    private readonly INotificationPreferenceChecker _preferences = Substitute.For<INotificationPreferenceChecker>();
    private readonly IEmailProvider _provider = Substitute.For<IEmailProvider>();
    private readonly RecordingLogger<IdentityMailDelivery> _logger = new();

    [Theory]
    [InlineData("OrganizationCreated", false)]
    [InlineData("OrganizationCreated", true)]
    [InlineData("OrganizationMemberAdded", false)]
    [InlineData("OrganizationMemberAdded", true)]
    public async Task OptionalMail_UsesTheIssuingTenantsUserPreference(string purpose, bool allowed)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IdentityMailReceipt receipt = LegacyReceipt(purpose);
        UserId user = UserId.Create(receipt.UserId!.Value);
        _preferences.IsChannelEnabledAsync(user, ChannelType.Email, purpose, ct).Returns(allowed);
        _provider.SendAsync(Arg.Any<EmailDeliveryRequest>(), ct).Returns(new EmailDeliveryResult(true, null));

        await DeliverAsync(receipt, ct);

        await _preferences.Received(1).IsChannelEnabledAsync(user, ChannelType.Email, purpose, ct);
        await _provider.Received(allowed ? 1 : 0).SendAsync(Arg.Any<EmailDeliveryRequest>(), ct);
    }

    [Fact]
    public async Task SystemOrganizationWithNoCreatorHasNoRecipient()
    {
        IdentityMailReceipt receipt = LegacyReceipt("OrganizationCreated") with { Recipients = [], UserId = null };
        await DeliverAsync(receipt, TestContext.Current.CancellationToken);
        _preferences.ReceivedCalls().Should().BeEmpty();
        _provider.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task FanOut_DeduplicatesAndContinuesAfterProviderErrorsWithoutLoggingSensitiveDetails()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IdentityMailReceipt receipt = LegacyReceipt("AccessRequested") with
        {
            Recipients = ["a@example.org", "b@example.org", "a@EXAMPLE.ORG", "c@example.org", "d@example.org"]
        };
        List<string> sent = [];
        _provider.SendAsync(Arg.Any<EmailDeliveryRequest>(), ct).Returns(call =>
        {
            string address = call.Arg<EmailDeliveryRequest>().To;
            sent.Add(address);
            return address switch
            {
                "b@example.org" => new EmailDeliveryResult(false, $"sensitive {address}"),
                "c@example.org" => throw new IOException($"sensitive {address}"),
                _ => new EmailDeliveryResult(true, null)
            };
        });

        await DeliverAsync(receipt, ct);

        sent.Should().Equal("a@example.org", "b@example.org", "c@example.org", "d@example.org");
        _preferences.ReceivedCalls().Should().BeEmpty();
        _logger.Entries.Should().HaveCount(2);
        foreach (LogEntry failure in _logger.Entries)
        {
            failure.Level.Should().Be(LogLevel.Error);
            failure.Message.Should().Contain(receipt.OperationId.ToString()).And.NotContain("@").And.NotContain("sensitive");
            failure.Exception.Should().BeNull();
        }
    }

    [Fact]
    public async Task ReceiptTimeoutDuringFanOut_DoesNotReplayPreviousRecipients()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IdentityMailReceipt receipt = LegacyReceipt("AccessRequested") with
        {
            Recipients = ["a@example.org", "b@example.org", "c@example.org"]
        };
        IIdentityMailReader reader = Substitute.For<IIdentityMailReader>();
        int reads = 0;
        // The admission read and A succeed. Only B's pre-send check fails.
        reader.FindAsync(receipt.OperationId, ct).Returns(_ =>
            ++reads == 3 ? throw new TimeoutException("sensitive b@example.org") : receipt);
        _provider.SendAsync(Arg.Any<EmailDeliveryRequest>(), ct).Returns(new EmailDeliveryResult(true, null));

        await DeliverAsync(receipt, ct, reader);

        reads.Should().Be(4);
        await _provider.Received(1).SendAsync(Arg.Is<EmailDeliveryRequest>(r => r.To == "a@example.org"), ct);
        await _provider.DidNotReceive().SendAsync(Arg.Is<EmailDeliveryRequest>(r => r.To == "b@example.org"), ct);
        await _provider.Received(1).SendAsync(Arg.Is<EmailDeliveryRequest>(r => r.To == "c@example.org"), ct);
        _logger.Entries.Should().ContainSingle().Which.Message.Should().NotContain("sensitive").And.NotContain("@");
    }

    private static IdentityMailReceipt LegacyReceipt(string purpose)
    {
        IdentityMailCase example = IdentityMailCase.All(Guid.NewGuid(), DateTimeOffset.UtcNow)
            .Single(item => item.Receipt.Purpose == purpose);
        return example.Receipt with { Managed = false };
    }

    private async Task DeliverAsync(IdentityMailReceipt receipt, CancellationToken ct, IIdentityMailReader? reader = null)
    {
        if (reader is null)
        {
            reader = Substitute.For<IIdentityMailReader>();
            reader.FindAsync(receipt.OperationId, ct).Returns(receipt);
        }
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AuthUrl"] = "https://auth.example.org",
            ["ServiceUrls:WebUrl"] = "https://web.example.org"
        }).Build();

        ServiceCollection services = new();
        services.AddOptions<ManagedEmailOptions>().Configure(options => options.IdentityEnabled = true);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(reader);
        services.AddSingleton<ILogger<IdentityMailDelivery>>(_logger);
        services.AddSingleton(_provider);
        services.AddSingleton(new IdentityMailRenderer(
            new SimpleEmailTemplateService(NullLogger<SimpleEmailTemplateService>.Instance, configuration), configuration));
        services.AddScoped<ITenantContextSetter, TenantContext>();
        services.AddScoped<ITenantContextFactory, TenantContextFactory>();
        services.AddScoped(scope =>
        {
            TenantContext context = (TenantContext)scope.GetRequiredService<ITenantContextSetter>();
            context.TenantId.Value.Should().Be(receipt.TenantId!.Value);
            return _preferences;
        });
        services.AddSingleton<IdentityMailDelivery>();
        await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        await provider.GetRequiredService<IdentityMailDelivery>().ReceiveAsync((IntegrationEvent)receipt.Event, ct);
    }
}
