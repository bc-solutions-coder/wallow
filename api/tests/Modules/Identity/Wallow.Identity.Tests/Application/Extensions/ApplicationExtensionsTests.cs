using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Application.Extensions;

namespace Wallow.Identity.Tests.Application.Extensions;

public class ApplicationExtensionsTests
{
    [Fact]
    public void AddIdentityApplication_RegistersValidatorsFromAssembly()
    {
        ServiceCollection services = new ServiceCollection();

        services.AddIdentityApplication();

        using ServiceProvider provider = services.BuildServiceProvider();
        IEnumerable<IValidator<BootstrapAdminCommand>> validators =
            provider.GetServices<IValidator<BootstrapAdminCommand>>();

        validators.Should().ContainSingle().Which.Should().BeOfType<BootstrapAdminValidator>();
    }
}
