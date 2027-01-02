using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Application.Commands.BootstrapAdmin;

public sealed class BootstrapAdminHandler(IBootstrapAdminService bootstrapAdminService)
{
    public async Task<Result> Handle(BootstrapAdminCommand command, CancellationToken ct) =>
        await bootstrapAdminService.TryInstallAsync(command, ct)
            ? Result.Success()
            : Result.Failure(IdentityErrors.SetupUnavailable);
}
