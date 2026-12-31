using NSubstitute;
using Wallow.Shared.Infrastructure.Core.Middleware;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Shared.Infrastructure.Tests.Messaging;

public class TenantStampingMiddlewareTests
{
    [Fact]
    public void Before_WhenTenantIsResolved_SetsHeader()
    {
        Guid tenantGuid = Guid.NewGuid();
        ITenantContext tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(true);
        tenantContext.TenantId.Returns(TenantId.Create(tenantGuid));
        Envelope envelope = new();

        TenantStampingMiddleware.Before(envelope, tenantContext);

        envelope.Headers["X-Tenant-Id"].Should().Be(tenantGuid.ToString());
    }

    [Fact]
    public void Before_PreservesAnEnrolledLocalTenantAcrossWorkerScopes()
    {
        Guid producer = Guid.NewGuid();
        ITenantContext worker = Substitute.For<ITenantContext>();
        worker.IsResolved.Returns(true);
        worker.TenantId.Returns(TenantId.New());
        Envelope envelope = new() { Destination = new Uri("local://notifications") };
        envelope.Headers["X-Tenant-Id"] = producer.ToString();

        TenantStampingMiddleware.Before(envelope, worker);

        envelope.Headers["X-Tenant-Id"].Should().Be(producer.ToString());
    }

    [Fact]
    public void Before_WhenTenantIsNotResolved_DoesNotSetHeader()
    {
        ITenantContext tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(false);
        Envelope envelope = new();

        TenantStampingMiddleware.Before(envelope, tenantContext);

        envelope.Headers.Should().NotContainKey("X-Tenant-Id");
    }
}
