namespace Wallow.Identity.Application.Interfaces;

public interface IRoleCatalog
{
    Task<IReadOnlyList<string?>> GetNamesAsync(CancellationToken ct);
}
