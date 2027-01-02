namespace Wallow.Shared.Contracts.Identity;

public interface IProductCleanupParticipant
{
    string Name { get; }
    Task CleanupAsync(ProductCleanupRequest request, CancellationToken cancellationToken);
}
