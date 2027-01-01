# Wallow.Shared.Contracts

Shared message types and service interfaces live here. Consumers reference this
project without pulling in another module's persistence or implementation.
The [project file](Wallow.Shared.Contracts.csproj) has no package or project references.

## Integration events

Use the event directories as the catalogue. The [base record](IIntegrationEvent.cs)
supplies an event ID and occurrence time. A declaration alone does not establish
that a publisher or subscriber is running. Check the [messaging guide](../../../../docs/architecture/messaging.md)
and follow the actual publish sites and handlers.

| Contracts | Examples |
| --- | --- |
| [Identity](Identity/Events/) | Sign-in, MFA, organizations, invitations, registered clients, telemetry |
| [Branding](Branding/Events/) | Client branding changes |
| [Inquiries](../../Modules/Inquiries/Wallow.Inquiries.Contracts/Events/) | Submissions, status changes, comments |
| [Delivery](Delivery/Events/) | Email, SMS and push delivery |
| [Notifications](Notifications/Events/) | Notification creation |

The Inquiries events live in `Wallow.Inquiries.Contracts` and retain the v1 namespace
`Wallow.Shared.Contracts.Inquiries.Events`.

Prefer past-tense facts with the identifiers a consumer needs. Keep persistence
entities out of messages. Use serializable values and shared types such as
[MembershipTransition](Identity/Events/MembershipTransition.cs).

## Service contracts and commands

Use a service when a caller needs an immediate result. Keep query methods
read-only and expose mutations explicitly. Check the specific interface for
return types, cancellation and error behavior.

- [Identity](Identity/) provides user queries, user operations, client lookup and
  scope checks. [IsActiveMemberAsync](Identity/IUserQueryService.cs) checks the resolved
  organization, membership and account lockout before managed push delivery.
  [Setup](Setup/) exposes the initial setup state.
- [Branding](Branding/) exposes client branding. [Storage](Storage/) owns file
  operations and [Notifications](Notifications/Email/) provides email delivery.
- [Realtime](Realtime/) holds host dispatch, presence and access revocation
  contracts. [RateLimiting](RateLimiting/) defines the shared window counter.
- The [upload command](Storage/Commands/UploadFileCommand.cs) lives here. Its
  [controller](../../Modules/Storage/Wallow.Storage/Features/UploadFile/StorageController.UploadFile.cs),
  [validator and handler](../../Modules/Storage/Wallow.Storage/Features/UploadFile/)
  belong to Storage. A shared declaration does not imply cross-module dispatch.

API key management is local to [Identity](../../Modules/Identity/README.md#api-keys-v1identityauthkeys).
