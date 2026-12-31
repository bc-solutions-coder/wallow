using Microsoft.Extensions.Options;

namespace Wallow.Identity.Infrastructure.Options;

public sealed class InvalidClientLockoutOptionsValidator : IValidateOptions<InvalidClientLockoutOptions>
{
    public ValidateOptionsResult Validate(string? name, InvalidClientLockoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> failures = [];
        if (options.FailureThreshold <= 0)
        {
            failures.Add("Identity:InvalidClientLockout:FailureThreshold must be positive.");
        }

        if (options.WindowMinutes <= 0)
        {
            failures.Add("Identity:InvalidClientLockout:WindowMinutes must be positive.");
        }

        if (options.LockoutMinutes <= 0)
        {
            failures.Add("Identity:InvalidClientLockout:LockoutMinutes must be positive.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
