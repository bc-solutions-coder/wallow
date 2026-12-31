namespace Wallow.Shared.Contracts.Identity;

/// <summary>
/// The Identity operation is authoritative for ownership, payload and the original deadline.
/// Read again immediately before transport. Never log, persist or forward the returned event.
/// </summary>
public interface IIdentityMailReader
{
    Task<IdentityMailReceipt?> FindAsync(Guid operationId, CancellationToken cancellationToken);
}

public sealed record IdentityMailReceipt(
    Guid OperationId,
    string Purpose,
    Guid? TenantId,
    DateTime ExpiresAt,
    object Event,
    IReadOnlyList<string> Recipients,
    Guid? UserId,
    bool Managed = true)
{
    public override string ToString() => $"{Purpose} ({OperationId})";
}
