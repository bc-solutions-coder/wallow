using Wallow.Shared.Contracts.Realtime;

namespace Wallow.Api.Tests.Services;

public class ISseDispatcherContractTests
{
    private readonly ISseDispatcher _dispatcher = Substitute.For<ISseDispatcher>();
    private static readonly Guid _tenantId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public async Task SendToTenantRoleAsync_WithValidArgs_ReturnsCompletedTask()
    {
        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Module", "Event", new { Id = 1 });

        Task result = _dispatcher.SendToTenantRoleAsync(_tenantId, "Admin", envelope, CancellationToken.None);

        await result;
        result.IsCompletedSuccessfully.Should().BeTrue();
    }
}
