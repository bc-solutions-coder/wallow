namespace Wallow.Shared.Contracts.Identity;

public interface IProductDeletionDirectory
{
    Task<bool> IsPendingAsync(ProductCleanupRequest request, string participant, CancellationToken cancellationToken);
}
