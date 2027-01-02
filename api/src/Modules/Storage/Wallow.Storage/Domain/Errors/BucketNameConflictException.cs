using Wallow.Shared.Kernel.Domain;

namespace Wallow.Storage.Domain.Errors;

public sealed class BucketNameConflictException(Exception cause)
    : DomainException(StorageErrors.BucketAlreadyExists, innerException: cause);
