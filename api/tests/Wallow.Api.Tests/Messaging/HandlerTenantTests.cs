using System.Reflection;
using Wallow.Api.Messaging;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Api.Tests.Messaging;

[Trait("Category", "CrossTenant")]
public sealed class HandlerTenantTests
{
    private const string Service = "Wallow.Api";
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly DeliveryContract Business = new(DeliveryKind.Business);

    [Fact]
    public void EveryIntegrationEventHasAnExplicitReader()
    {
        Assembly[] contracts = [typeof(IntegrationEvent).Assembly, typeof(InquirySubmittedEvent).Assembly];
        Type[] events = [.. contracts.SelectMany(assembly => assembly.ExportedTypes)
            .Where(type => !type.IsAbstract && typeof(IIntegrationEvent).IsAssignableFrom(type))];

        events.Should().HaveCountGreaterThanOrEqualTo(47);
        foreach (Type type in events)
        {
            object message = Activator.CreateInstance(type)!;
            type.GetProperty("OrganizationId")?.SetValue(message, Tenant);
            type.GetProperty("TenantId")?.SetValue(message, Tenant);
            DeliveryContract.For(message).Kind.Should().BeOneOf(DeliveryKind.Management, DeliveryKind.Business);
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void CompatibleAddressesResolveOneOwner(bool native, bool header, bool payload)
    {
        Envelope envelope = Local();
        if (native)
        {
            envelope.TenantId = Tenant.ToString("D");
        }

        if (header)
        {
            envelope.Headers[TenantDelivery.TenantHeader] = Tenant.ToString("D");
        }

        DeliveryContract contract = new(DeliveryKind.Business, payload ? Tenant : null);
        HandlerTenant.Validate(envelope, contract, Service).Should().Be(new DeliveryOwner(Tenant, null));
    }

    [Theory]
    [InlineData("blank")]
    [InlineData("invalid")]
    [InlineData("zero")]
    [InlineData("native")]
    [InlineData("missing")]
    [InlineData("header")]
    [InlineData("product")]
    [InlineData("alias")]
    [InlineData("remote")]
    [InlineData("wrong-source")]
    [InlineData("missing-source")]
    [InlineData("missing-route")]
    [InlineData("foreign-owner")]
    public void MalformedOrMixedDeliveryIsRejected(string scenario)
    {
        Envelope envelope = Local();
        envelope.TenantId = Tenant.ToString("D");
        DeliveryContract contract = Business;
        switch (scenario)
        {
            case "blank": envelope.Headers[TenantDelivery.TenantHeader] = ""; break;
            case "invalid": envelope.Headers[TenantDelivery.TenantHeader] = "bad"; break;
            case "zero": envelope.TenantId = Guid.Empty.ToString("D"); break;
            case "native": envelope.TenantId = "bad"; break;
            case "missing": envelope.TenantId = null; break;
            case "header": envelope.Headers[TenantDelivery.TenantHeader] = Guid.NewGuid().ToString("D"); break;
            case "product": envelope.Headers[TenantDelivery.ProductHeader] = ""; break;
            case "alias": envelope.Headers["x-tenant-id"] = Guid.NewGuid().ToString("D"); break;
            case "remote": envelope.Destination = new Uri("https://external.example"); break;
            case "wrong-source": envelope.Source = "external"; break;
            case "missing-source": envelope.Source = null; break;
            case "missing-route": envelope.Destination = null; break;
            case "foreign-owner": contract = Business with { TenantId = Guid.NewGuid() }; break;
        }

        Action verify = () => HandlerTenant.Validate(envelope, contract, Service);
        verify.Should().Throw<UnauthorizedAccessException>();
    }

    [Fact]
    public void OwnerlessAccountEventsCannotAdoptAnEnvelopeOwner()
    {
        EmailVerifiedEvent data = new()
        {
            UserId = Guid.NewGuid(), FirstName = "Contact", LastName = "Owner", Email = "contact@example.com"
        };
        DeliveryContract contract = DeliveryContract.For(data);
        contract.Kind.Should().Be(DeliveryKind.Management);
        Envelope envelope = Local();
        envelope.TenantId = Tenant.ToString("D");
        Action verify = () => HandlerTenant.Validate(envelope, contract, Service);
        verify.Should().Throw<UnauthorizedAccessException>();
    }

    [Fact]
    public void DeletionRequiresMatchingParentAndNoProduct()
    {
        OrganizationDeletedEvent data = new()
        {
            TenantId = Tenant, OrganizationId = Tenant, OrganizationName = "Retired", RecipientEmails = [], ActorId = Guid.NewGuid()
        };

        DeliveryContract contract = DeliveryContract.For(data);
        contract.State.Should().Be(TenantLifecycle.Deleted);
        Envelope envelope = Local();
        envelope.Headers[TenantDelivery.ProductHeader] = Product.ToString("D");
        Action verify = () => HandlerTenant.Validate(envelope, contract, Service);
        verify.Should().Throw<UnauthorizedAccessException>();

        Action mixed = () => DeliveryContract.For(data with { OrganizationId = Guid.NewGuid() });
        mixed.Should().Throw<UnauthorizedAccessException>();
    }

    [Fact]
    public void ChildSendExplicitlySuppliesNativeAndTransitionFields()
    {
        DeliveryOptions options = TenantDelivery.For(Tenant, Product);
        options.TenantId.Should().Be(Tenant.ToString("D"));
        options.Headers[TenantDelivery.TenantHeader].Should().Be(options.TenantId);
        options.Headers[TenantDelivery.ProductHeader].Should().Be(Product.ToString("D"));
    }

    private static Envelope Local() => new() { Source = Service, Destination = new Uri("local://inquiries") };
}
