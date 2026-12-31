# Wallow.Shared.Api

The API host and module controllers share these HTTP utilities. Keep operation-specific
requests and responses in the owning [vertical slice](../../../../docs/architecture/overview.md).

- [ApiHealthCheck](ApiHealthCheck.cs) implements the shared health check.
- [ResultExtensions](Extensions/ResultExtensions.cs) maps `Result` and `Result<T>` to HTTP responses.
- [Problems](Problems/) defines the Problem Details contract and response writer.
- [Settings](Settings/) contains the shared `SettingUpdateRequest` record and key validation.

See [`../README.md`](../README.md) for the full shared-library index.
