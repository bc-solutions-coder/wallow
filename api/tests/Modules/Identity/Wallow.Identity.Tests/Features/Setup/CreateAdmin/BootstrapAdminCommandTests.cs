using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Tests.Application.Commands;

public sealed class BootstrapAdminCommandTests
{
    private static readonly BootstrapAdminCommand _command =
        new("admin@example.org", "Passw0rd!", "Platform", "Operator", "North");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_maps_the_atomic_installation_decision(bool installed)
    {
        IBootstrapAdminService service = Substitute.For<IBootstrapAdminService>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        service.TryInstallAsync(_command, ct).Returns(installed);
        BootstrapAdminHandler handler = new(service);

        Result result = await handler.Handle(_command, ct);

        result.IsSuccess.Should().Be(installed);
        if (!installed)
        {
            result.Error.Code.Should().Be(IdentityErrors.SetupUnavailable.Code);
        }

        await service.Received(1).TryInstallAsync(_command, ct);
    }

    [Fact]
    public async Task Handle_never_reports_success_if_the_installation_transaction_fails()
    {
        IBootstrapAdminService service = Substitute.For<IBootstrapAdminService>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        service.TryInstallAsync(_command, ct).Returns(Task.FromException<bool>(new InvalidOperationException("Storage unavailable")));
        Func<Task> handle = () => new BootstrapAdminHandler(service).Handle(_command, ct);
        await handle.Should().ThrowAsync<InvalidOperationException>().WithMessage("Storage unavailable");
    }
}
