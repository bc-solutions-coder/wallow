# Realtime

Wallow's realtime system is split into two channels:

- **SSE (Server-Sent Events)** -- one-way server-to-client delivery for notifications and events, with audience scoping by permission, role, or user
- **SignalR** -- bidirectional communication for presence, page context, and group management

## Architecture

```
                        +-------------------------------------------+
                        |              Client (Browser)             |
                        |                                           |
                        |   SSE client (/events)     SignalR Hub    |
                        |   <- notifications          <-> presence  |
                        |   <- events                 <-> groups    |
                        |   <- alerts                 <-> page ctx  |
                        +------+----------------------------+-------+
                               |                            |
                    SSE (text/event-stream)           WebSocket/LP
                               |                            |
                        +------v----------------------------v-------+
                        |                 API Instance               |
                        |                                           |
                        |   SseEndpoint        RealtimeHub          |
                        |       |                   |               |
                        |   SseConnectionManager    |               |
                        |       |              PresenceService      |
                        |   SseRedisSubscriber      |               |
                        +------+--------------------+---------------+
                               |                    |
                        Valkey pub/sub         Valkey backplane
                        (sse:tenant:*          (SignalR scale-out)
                         sse:user:*)
```

## When to Use Each Channel

| Use Case | Channel | Why |
|----------|---------|-----|
| In-app notifications | SSE | One-way updates on an open connection. See [browser push](../development/browser-push.md) for background notifications. |
| Event broadcasts (inquiry updates) | SSE | One-way with permission filtering |
| Presence / online status | SignalR | Bidirectional, needs group management |
| Page context tracking | SignalR | Bidirectional, updates shared state |
| Group join/leave | SignalR | Requires client-initiated actions |

## SSE (Server-Sent Events)

### Endpoint

```
GET /events?subscribe=Inquiries,Notifications
Authorization: Bearer <jwt>
Accept: text/event-stream
```

This is a direct API request. The [SSE endpoint](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Endpoints/SseEndpoint.cs)
requires authorization and a resolved tenant. It returns HTTP 400 if tenant resolution
fails. For a [BFF](../integrations/bff-pattern.md) client, the BFF must forward an
authenticated streaming request. Its session cookie belongs to the BFF. Keep bearer
tokens on the server.

Use the exact, case-sensitive `RealtimeEnvelope.Module` names, separated by commas
without spaces. Omitting `subscribe` creates an empty subscription. The API sends
each matching envelope as JSON in an SSE `data` field.

### ISseDispatcher

Modules send events through `ISseDispatcher` (in `api/src/Shared/Wallow.Shared.Contracts/Realtime/ISseDispatcher.cs`):

```csharp
public interface ISseDispatcher
{
    Task SendToTenantAsync(Guid tenantId, RealtimeEnvelope envelope, CancellationToken ct = default);
    Task SendToTenantPermissionAsync(Guid tenantId, string permission, RealtimeEnvelope envelope, CancellationToken ct = default);
    Task SendToTenantRoleAsync(Guid tenantId, string role, RealtimeEnvelope envelope, CancellationToken ct = default);
    Task SendToUserAsync(string userId, RealtimeEnvelope envelope, CancellationToken ct = default);
}
```

### Audience Selection

| Method | How the dispatcher routes the envelope |
|--------|----------------------------------------|
| `SendToTenantAsync` | Publishes to the tenant channel, retaining any audience fields the caller supplied. |
| `SendToTenantPermissionAsync` | Sets `RequiredPermission` before publishing to the tenant channel. |
| `SendToTenantRoleAsync` | Sets `RequiredRole` before publishing to the tenant channel. |
| `SendToUserAsync` | Publishes to the user channel. It leaves the envelope unchanged. |

[User connections](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Services/SseConnectionManager.cs)
are selected by user ID across the user's active connections. Use a tenant channel
and an explicit `TargetUserId` when a new message must reach only that user within
one tenant.

### RealtimeEnvelope

`RealtimeEnvelope` (in `api/src/Shared/Wallow.Shared.Contracts/Realtime/RealtimeEnvelope.cs`) carries the event payload and optional audience-scoping fields:

```csharp
public sealed record RealtimeEnvelope(
    string Type,
    string Module,
    object Payload,
    DateTime Timestamp,
    string? CorrelationId = null,
    string? RequiredPermission = null,
    string? RequiredRole = null,
    string? TargetUserId = null)
{
    public static RealtimeEnvelope Create(string module, string type, object payload, string? correlationId = null)
        => new(type, module, payload, DateTime.UtcNow, correlationId);
}
```

### SSE Connection Filtering

[RedisSseDispatcher](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Services/RedisSseDispatcher.cs)
publishes to Valkey. `SseRedisSubscriber` selects local connections by tenant or
user according to the channel. For each candidate, `SseConnectionManager.ShouldDeliver`
checks the module subscription, then any required permission, role and target user ID
against the connection's saved state. Each connection buffers up to 100 envelopes
and drops the oldest when full.

### SSE Infrastructure

| Component | Location | Purpose |
|-----------|----------|---------|
| `ISseDispatcher` | `api/src/Shared/Wallow.Shared.Contracts/Realtime/` | Dispatch interface for modules |
| `RedisSseDispatcher` | `api/src/Wallow.Api/Services/` | Publishes events to Valkey channels |
| `SseConnectionManager` | `api/src/Wallow.Api/Services/` | Tracks active connections and filters delivery |
| `SseConnectionState` | `api/src/Wallow.Api/Services/` | Per-connection metadata (user, tenant, modules, permissions, roles) |
| `SseRedisSubscriber` | `api/src/Wallow.Api/Services/` | Background service that subscribes to Valkey and fans out to connections |
| `SseEndpoint` | `api/src/Wallow.Api/Endpoints/` | HTTP GET `/events` endpoint |
| `RealtimeAccessRevoker` | `api/src/Wallow.Api/Services/` | Closes local connections by user and tenant or by client ID |
| `RealtimeConnectionRegistry` | `api/src/Wallow.Api/Services/` | Tracks open hub connections (with their `HubCallerContext`) so a revocation can abort them |
| `SignalRRealtimeDispatcher` | `api/src/Wallow.Api/Services/` | Implements `IRealtimeDispatcher` over the SignalR hub context |
| `SubClaimUserIdProvider` | `api/src/Wallow.Api/Hubs/` | Resolves the SignalR user identifier from the `sub`/NameIdentifier claim so `Clients.User(...)` targets the right user |

### Valkey Channel Naming

| Channel Pattern | Purpose |
|----------------|---------|
| `sse:tenant:{tenantId}` | Tenant-scoped events, including broadcasts and filters by permission, role or target user |
| `sse:user:{userId}` | User-targeted events across tenants |

### Mid-Session JWT Limitation

The server captures permissions and roles from the authenticated principal when
the stream opens. Reconnect to refresh them. [RealtimeAccessRevoker](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Services/RealtimeAccessRevoker.cs)
can also close existing SSE and hub connections in the current API process,
either for a user within a tenant or by client ID. Continue to enforce permissions
on every API request.

## SignalR

SignalR handles bidirectional features and broadcasts presence changes to groups.

### RealtimeHub

Located at `api/src/Wallow.Api/Hubs/RealtimeHub.cs`, mapped to `/hubs/realtime`.

| Hub Method | Purpose | Direction |
|------------|---------|-----------|
| `JoinGroup` | Client requests an allowed group prefix. Tenant-prefixed groups also check the tenant ID. | Client -> Server |
| `LeaveGroup` | Client leaves a SignalR group | Client -> Server |
| `UpdatePageContext` | Client reports current page; triggers `PageViewersUpdated` broadcast | Client -> Server |

On connect, the hub automatically joins the user to their tenant group (`tenant:{tenantId}`) and, for staff users (admin/manager roles), also to `tenant:{tenantId}:staff`. A `UserOnline` presence event is broadcast to the tenant group. On disconnect, a `UserOffline` event is broadcast if the user has no remaining connections.

### IRealtimeDispatcher

SignalR's dispatch interface (in `api/src/Shared/Wallow.Shared.Contracts/Realtime/IRealtimeDispatcher.cs`):

```csharp
public interface IRealtimeDispatcher
{
    Task SendToUserAsync(string userId, RealtimeEnvelope envelope, CancellationToken ct = default);
    Task SendToGroupAsync(string groupId, RealtimeEnvelope envelope, CancellationToken ct = default);
    Task SendToTenantAsync(Guid tenantId, RealtimeEnvelope envelope, CancellationToken ct = default);
}
```

### Presence Service

[IPresenceService](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Contracts/Realtime/IPresenceService.cs)
tracks connections, page context and online users across API instances.
The service groups viewers and user connections by tenant. At disconnect it
looks up the tenant by connection ID before cleaning up membership. See the
[Valkey presence keys and expiration rules](caching.md#presence-tracking)
for connection-only lookups and the hash that relies on explicit cleanup.

### Group Naming Conventions

| Group Pattern | Purpose |
|---------------|---------|
| `tenant:{tenantId}` | All members of a tenant |
| `tenant:{tenantId}:staff` | Admin and manager users in a tenant |
| `page:{tenantId}:{pageContext}` | Users viewing a specific page |

### SignalR Backplane

SignalR uses Valkey as a backplane to synchronize messages across API instances. The backplane reuses the singleton `IConnectionMultiplexer` registered in `Program.cs`.

## Handler Checklist

1. Choose the channel and audience. Check tenant and user scope before sending sensitive data.
2. Set the exact module name in `RealtimeEnvelope.Create()`.
3. Test delivery and exclusion with the actual permission claims and subscriptions.
4. Use SignalR if the interaction requires a client response.

## Current SSE Handler Reference

Notifications handles the [Inquiries events](https://github.com/bc-solutions-coder/wallow/tree/main/api/src/Modules/Notifications/Wallow.Notifications/EventHandlers)
only when a tenant is resolved. The table describes routing before connection filtering.

| Handler | Dispatch method | Audience or filter |
|---------|-----------------|--------------------|
| `InquiryCommentAddedSseHandler` for internal comments or public comments by the submitter | `SendToTenantPermissionAsync` | `InquiriesRead` |
| `InquiryCommentAddedSseHandler` for other public replies | `SendToTenantAsync` | `TargetUserId` selects the linked submitter in the inquiry tenant. Guests receive no SSE reply. |
| `InquirySubmittedSseHandler` | `SendToTenantAsync` | Envelope requires `InquiriesRead` |
| `InquiryStatusChangedSseHandler` | `SendToTenantAsync` | Envelope requires `InquiriesRead` |
| `SseNotificationService.SendToUserAsync` | `SendToTenantAsync` | `TargetUserId` selects the notification recipient in the resolved tenant. |

The SSE filter compares literal permission claims.
[ScopePermissionMapper](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Kernel/Identity/Authorization/ScopePermissionMapper.cs)
maps the `inquiries.read` scope to `InquiriesRead`. The handlers use that permission for
staff updates. Comment delivery also requires the message tenant to match the resolved scope.

A reader who also submitted the inquiry retains staff access to internal comments over
HTTP and SSE. A submitter without `InquiriesRead` sees only public comments. Internal
comments never generate in-app previews or email, regardless of the submitter’s roles.
The [authenticated stream tests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Api.Tests/Integration/Inquiries/InquiryHttpTests.Realtime.cs)
exercise both subscriptions across concurrent sessions, revocation and reconnect.

## Troubleshooting

### SSE Issues

**Events not arriving:**
- Verify the `subscribe` query param includes the event's module
- Compare the connection's permission and role claims with the exact strings in the envelope
- Verify Valkey pub/sub is connected (check `SseRedisSubscriber` logs)

**Stale permission filtering:**
- Reconnect with refreshed credentials after a permission change.

**Connection drops:**
- `EventSource` handles automatic reconnection
- Check server logs for connection cleanup in `SseEndpoint`

### SignalR Issues

**Connection fails silently:**
- Check browser console for CORS errors
- Verify JWT token is being sent correctly
- Check server logs for authentication failures

**Presence not updating:**
- Verify client joined the correct group after connection/reconnection
- Check Valkey connectivity for backplane

### Debugging

Enable detailed logging:

```json
{
  "Logging": {
    "LogLevel": {
      "Wallow.Api.Services.SseConnectionManager": "Debug",
      "Wallow.Api.Services.SseRedisSubscriber": "Debug",
      "Wallow.Api.Hubs.RealtimeHub": "Debug"
    }
  }
}
```

## Related Documentation

- [Caching](caching.md) — the Valkey instance backing pub/sub and the SignalR backplane
- [Authorization](authorization.md) — where the permission and role claims the SSE filter reads come from
- [Messaging](messaging.md) — how modules publish and handle integration events
- [Observability](../operations/observability.md) — connection and delivery telemetry
