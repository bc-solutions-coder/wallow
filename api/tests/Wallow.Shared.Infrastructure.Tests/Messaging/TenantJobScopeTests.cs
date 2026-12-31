using Wallow.Shared.Infrastructure.Core.Middleware;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Shared.Infrastructure.Tests.Messaging;

[Trait("Category", "CrossTenant")]
public sealed class TenantJobScopeTests
{
    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("cancelled")]
    public async Task SubsequentWorkCannotInheritThePreviousTenant(string outcome)
    {
        TenantContext context = new();
        TenantContextFactory scopes = new(context);
        TenantId first = TenantId.New();
        TenantId second = TenantId.New();

        try
        {
            using IDisposable scope = scopes.CreateScope(first);
            await Task.Yield();
            AmbientTenant.Current.Should().Be(first);
            if (outcome == "failure")
            {
                throw new InvalidOperationException("Simulated job failure");
            }

            if (outcome == "cancelled")
            {
                new CancellationToken(canceled: true).ThrowIfCancellationRequested();
            }
        }
        catch (InvalidOperationException ex) when (ex.Message == "Simulated job failure")
        {
            // Continue as a worker would after recording a failed attempt.
        }
        catch (OperationCanceledException) when (outcome == "cancelled")
        {
            // Cancellation must release the same scope as successful work.
        }

        context.IsResolved.Should().BeFalse();
        AmbientTenant.Current.Should().Be(default(TenantId));
        Envelope unscoped = new();
        TenantStampingMiddleware.Before(unscoped, context);
        unscoped.Headers.Should().NotContainKey("X-Tenant-Id");

        using IDisposable next = scopes.CreateScope(second);
        Envelope outbound = new();
        TenantStampingMiddleware.Before(outbound, context);
        outbound.Headers["X-Tenant-Id"].Should().Be(second.Value.ToString());
    }
}
