namespace Wallow.Identity.Application.Queries.IsSetupRequired;

/// <summary>
/// Reports whether the installation has been initialized.
/// </summary>
public interface ISetupStatusChecker
{
    Task<bool> IsSetupRequiredAsync(CancellationToken ct = default);
}
