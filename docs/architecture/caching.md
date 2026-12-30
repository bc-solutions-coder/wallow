# Caching

This guide covers caching patterns in Wallow using Valkey (a Redis-compatible key-value store).

## Overview

Valkey supports distributed caching, SignalR, SSE delivery and presence.
It also holds state such as the ASP.NET Data Protection key ring and BFF
sessions in production. Keep Valkey in the [deployment backup](../operations/deployment.md#confirm-the-target-and-take-a-backup).
Flushing a shared instance can invalidate sessions. Identity stores and
validates [API keys in PostgreSQL](../development/database-development.md#api-key-storage)
without consulting Valkey.

## Configuration

### Connection String

The API reads `ConnectionStrings:Redis`. Aspire injects it. For a standalone API,
follow the [manual Compose procedure](../getting-started/developer-guide.md#manual-compose)
so the API and Web use the same authenticated Valkey instance.

Common connection options:

| Option | Description | Example |
|--------|-------------|---------|
| `abortConnect` | Don't fail on startup if unavailable | `false` |
| `connectTimeout` | Connection timeout in ms | `5000` |
| `syncTimeout` | Sync operation timeout in ms | `5000` |
| `password` | Authentication password | `your-password` |
| `ssl` | Enable TLS | `true` |
| `allowAdmin` | Enable admin commands (tests only) | `true` |

### Persistence and availability

Both [local](https://github.com/bc-solutions-coder/wallow/blob/main/docker/docker-compose.yml)
and [production](https://github.com/bc-solutions-coder/wallow/blob/main/docker/docker-compose.production.yml)
Compose enable append-only persistence and require a password. Local Compose
uses `allkeys-lru` at `VALKEY_MAXMEMORY`. Production uses `volatile-lru` at
256 MB. If memory is exhausted and there are no eligible expiring keys,
writes can fail. Monitor errors and memory pressure in addition to hit rate.

## Distributed caching and SignalR

[API startup](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Program.cs)
registers one `IConnectionMultiplexer` for the API, its `IDistributedCache`
and the SignalR backplane. `InstrumentedDistributedCache` counts hits and
misses on the cache abstraction. Direct Valkey calls bypass those metrics.
The backplane uses pub/sub with `SignalR:RedisPrefix` (default `Wallow`).
Use distinct deployments or namespaces where isolation is needed.

A cache miss is a successful lookup with no value. An outage is a failed
operation. Decide how each caller handles both cases and test them separately.
When adding a tenant-specific cache, scope keys by tenant and resource,
choose an expiry and invalidate the appropriate entries on writes.

## Presence tracking

[RedisPresenceService](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Services/RedisPresenceService.cs)
uses tenant-specific hashes and sets plus two connection lookups.

| Key | Use | Expiry on write |
| --- | --- | --- |
| `presence:{tenantId}:conn2user` | Map connection to user | No TTL set by tracking. Disconnect removes the field. |
| `presence:{tenantId}:user:{userId}` | User connections | 30 minutes |
| `presence:{tenantId}:page:{pageContext}` | Page viewers | 30 minutes |
| `presence:conn:tenant:{connectionId}` | Find the tenant at disconnect | 30 minutes |
| `presence:connpage:{connectionId}` | Current page | 30 minutes |

The timeouts are per key. Missing disconnect cleanup can leave stale hash
entries. Presence is unsuitable as authorization evidence.

## Health Checks

Valkey health is monitored via ASP.NET Core health checks, registered with the `redis` name and `infrastructure` + `ready` tags. Check status at `/health/ready`.

## Testing

### Unit Tests

Mock `IDistributedCache` or `IConnectionMultiplexer` using NSubstitute. For direct Valkey operations, mock `IDatabase` via the multiplexer.

### Integration Tests

Use Testcontainers with the `valkey/valkey:9.2.2-alpine` image for integration tests that need a real Valkey instance. The test factory configures `allowAdmin=true` to enable `FlushDatabaseAsync` for state cleanup between tests.

## Related Documentation

- [Testing Guide](../development/testing.md)
- [Configuration Guide](../getting-started/configuration.md)
- [Realtime](realtime.md) — the SignalR side of the backplane described above
- [Authentication](authentication.md) — the sign-in ticket replay guard that writes to Valkey
