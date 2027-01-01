using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Domain.Entities;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

[Trait("Category", "E2E")]
[Trait("Fixture", "ZeptoMail")]
public sealed class ZeptoMailJourneyTests
{
    public static bool IsFixture => Environment.GetEnvironmentVariable("WALLOW_ZEPTOMAIL_JOURNEY") == "1";

    // Never run the multi-message outage/replay scenarios against a provider.
    [Fact(Skip = "Requires scripts/test-zeptomail.py", SkipUnless = nameof(IsFixture))]
    public async Task GuestStatusChange_SubmitsOneEmailThroughPrivateGateway()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string recipient = await File.ReadAllTextAsync("/fixture/recipient", ct);
        WallowUser account = WallowUser.Create("Other", "Address", $"account-{Guid.NewGuid():N}@example.org", TimeProvider.System);
        Organization owner = Organization.Create(default, "Owner", $"owner-{Guid.NewGuid():N}", account.Id, TimeProvider.System);
        Organization other = Organization.Create(default, "Other", $"other-{Guid.NewGuid():N}", account.Id, TimeProvider.System);
        await using JourneyHost host = new(owner.TenantId, pilot: true);
        host.UseKestrel(0);
        await host.SeedAsync(owner, other, account, ct);
        using IServiceScope scope = host.Services.CreateScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(owner.TenantId);
        InquiriesDbContext db = scope.ServiceProvider.GetRequiredService<InquiriesDbContext>();
        NotificationsDbContext mail = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        using HttpClient writer = host.As(owner.TenantId, "inquiries.write");
        await StatusWrites.RequireDurableConsumersAsync(db, ct);
        InquiryId id = await NotificationJourneyTests.SeedInquiryAsync(db, null, ct, recipient);
        await File.WriteAllTextAsync("/proof/inquiry", id.Value.ToString(), ct);
        await NotificationJourneyTests.PatchAsync(writer, id, "Reviewed", HttpStatusCode.OK, ct);
        Guid transition = (await db.StatusTransitions.SingleAsync(ct)).Id;
        await NotificationJourneyTests.ExpectDeliveryAsync(mail, transition, EmailStatus.Accepted, ct);
        await NotificationJourneyTests.AssertTotalsAsync(db, mail, 1, ct);
        using MailEvidence evidence = new();
        await evidence.RequireEmptyLoginSinkAsync(ct);
        await File.WriteAllTextAsync("/proof/verified", id.Value.ToString(), ct);
    }
}
