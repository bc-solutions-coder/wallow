using Wallow.Api.Messaging;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wolverine;

namespace Wallow.Api.Tests.Messaging;

[Trait("Category", "CrossTenant")]
public sealed class DeliveryMetadataRuleTests
{
    [Fact]
    public void ChildSendCopiesLegacyAddressWithoutChangingTheFactOrSchedule()
    {
        string tenant = Guid.NewGuid().ToString();
        string product = Guid.NewGuid().ToString();
        Envelope parent = new();
        parent.Headers[TenantDelivery.TenantHeader] = tenant;
        parent.Headers[TenantDelivery.ProductHeader] = product;
        DateTimeOffset due = DateTimeOffset.UtcNow.AddMinutes(2);
        InquiryStatusChangedEvent fact = new()
        {
            InquiryId = Guid.NewGuid(),
            OldStatus = "New",
            NewStatus = "Reviewed",
            ChangedAt = DateTime.UtcNow,
            SubmitterEmail = "test@example.com"
        };
        Envelope child = new(fact) { ScheduledTime = due };

        DeliveryMetadataRule.Stamp(parent, child);

        child.TenantId.Should().Be(tenant);
        child.Headers[TenantDelivery.TenantHeader].Should().Be(tenant);
        child.Headers[TenantDelivery.ProductHeader].Should().Be(product);
        child.Message.Should().BeSameAs(fact);
        child.ScheduledTime.Should().Be(due);
        parent.TenantId.Should().BeNull();
    }

    [Fact]
    public void SelfIdentifyingFactsSupplyBothWireFields()
    {
        Guid tenant = Guid.NewGuid();
        Envelope envelope = new(new OrganizationArchivedEvent
        {
            OrganizationId = tenant, TenantId = tenant, ArchivedBy = Guid.NewGuid()
        });
        new DeliveryMetadataRule().Modify(envelope);
        envelope.TenantId.Should().Be(tenant.ToString());
        envelope.Headers[TenantDelivery.TenantHeader].Should().Be(envelope.TenantId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConflictingChildOwnerFailsBeforePersistence(bool foreignProduct)
    {
        Guid tenant = Guid.NewGuid();
        Envelope parent = new() { TenantId = tenant.ToString() };
        parent.Headers[TenantDelivery.ProductHeader] = Guid.NewGuid().ToString();
        Envelope child = new(new EmailVerifiedEvent
        {
            UserId = Guid.NewGuid(), FirstName = "New", LastName = "Member",
            Email = "member@example.com", TenantId = foreignProduct ? tenant : Guid.NewGuid()
        });
        if (foreignProduct)
        {
            child.Headers[TenantDelivery.ProductHeader] = Guid.NewGuid().ToString();
        }

        Action stamp = () => DeliveryMetadataRule.Stamp(parent, child);
        stamp.Should().Throw<UnauthorizedAccessException>();
        child.TenantId.Should().BeNull();
        child.Headers.Should().NotContainKey(TenantDelivery.TenantHeader);
    }
}
