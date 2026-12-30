using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class SetupControllerTests
{
    private readonly IMessageBus _messageBus;
    private readonly IOrganizationService _organizationService;
    private readonly SetupController _controller;

    public SetupControllerTests()
    {
        _messageBus = Substitute.For<IMessageBus>();
        _organizationService = Substitute.For<IOrganizationService>();
        _organizationService
            .GetOrganizationsAsync(Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([]);
        _controller = new SetupController(_messageBus, _organizationService);
    }

    private static OrganizationDto Organization(string name) => new(Guid.NewGuid(), name, null, 0);
}
