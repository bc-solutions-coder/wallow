using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Application.Queries.IsSetupRequired;
using Wallow.Identity.Infrastructure.Options;
using Wallow.ServiceDefaults;

namespace Wallow.SeederService.Tests;

public sealed class SeederWorkerBootstrapAdminTests
{
    private readonly IBootstrapAdminService _installer = Substitute.For<IBootstrapAdminService>();
    private readonly ISetupStatusChecker _setup = Substitute.For<ISetupStatusChecker>();
    private readonly AdminBootstrapOptions _admin = new()
    {
        Email = "operator@example.org",
        Password = "Operator123!",
        FirstName = "Platform",
        LastName = "Operator",
        OrganizationName = "North"
    };

    [Fact]
    public async Task Fresh_installation_uses_the_same_atomic_command_as_anonymous_setup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _setup.IsSetupRequiredAsync(ct).Returns(true);
        BootstrapAdminCommand command = new(_admin.Email, _admin.Password, _admin.FirstName, _admin.LastName, _admin.OrganizationName);
        _installer.TryInstallAsync(command, ct).Returns(true);
        await RunAsync(_admin, ct);
        await _installer.Received(1).TryInstallAsync(command, ct);
    }

    [Fact]
    public async Task Completed_installation_ignores_new_seed_credentials()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _setup.IsSetupRequiredAsync(ct).Returns(false);
        await RunAsync(_admin, ct);
        await _installer.DidNotReceiveWithAnyArgs().TryInstallAsync(default!, default);
    }

    [Fact]
    public async Task Preexisting_account_never_receives_access_via_seed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _setup.IsSetupRequiredAsync(ct).Returns(true);
        _installer.TryInstallAsync(Arg.Any<BootstrapAdminCommand>(), ct).Returns(false);
        Func<Task> seed = () => RunAsync(_admin, ct);
        await seed.Should().ThrowAsync<InvalidOperationException>().WithMessage("Admin bootstrap failed*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Email")]
    [InlineData("Password")]
    [InlineData("Name")]
    public async Task Incomplete_configuration_leaves_setup_open(string? missing)
    {
        switch (missing)
        {
            case "Email": _admin.Email = string.Empty; break;
            case "Password": _admin.Password = string.Empty; break;
            case "Name": _admin.OrganizationName = string.Empty; break;
        }

        await RunAsync(missing is null ? null : _admin, TestContext.Current.CancellationToken);
        await _setup.DidNotReceiveWithAnyArgs().IsSetupRequiredAsync(default);
        await _installer.DidNotReceiveWithAnyArgs().TryInstallAsync(default!, default);
    }

    private async Task RunAsync(AdminBootstrapOptions? admin, CancellationToken ct)
    {
        ServiceCollection services = new();
        services.AddSingleton(_installer);
        services.AddSingleton(_setup);
        services.AddSingleton<BootstrapAdminHandler>();
        await using ServiceProvider sp = services.BuildServiceProvider();
        using SeederWorker worker = new(sp.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new SeedOptions { Admin = admin }), Substitute.For<IHostApplicationLifetime>(),
            new WorkerRunOutcome(), NullLogger<SeederWorker>.Instance);
        await worker.BootstrapAdminAsync(sp, ct);
    }
}
