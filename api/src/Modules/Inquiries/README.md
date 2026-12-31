# Inquiries Module

## Overview

The Inquiries module handles contact form submissions and inquiry management. Authenticated users submit inquiries with project details, and administrators review, respond to, and track them through a defined workflow. The module supports comments (internal and external), rate limiting via Valkey, and automatic submitter linking when a user later verifies their email.

The module follows Clean Architecture with CQRS patterns, using Wolverine for command/query handling and domain event dispatching. All records are tenant-scoped.

## Key Features

- **Inquiry Submission**: Capture name, email, phone, company, project type, budget, timeline, and message
- **Status Workflow**: Inquiries progress through New, Reviewed, Contacted, and Closed states
- **Comments**: Internal (staff-only) and external comments on inquiries
- **Submitter Linking**: Automatically links unassociated inquiries to user accounts when their email is verified (via `EmailVerifiedEvent`)
- **Rate Limiting**: Valkey-backed rate limiting (5 requests per 15 minutes per key)
- **Multi-tenancy**: Automatic tenant isolation via EF Core query filters
- **Event-Driven**: Domain events bridged to integration events for cross-module communication

## Architecture

```
src/Modules/Inquiries/
+-- Wallow.Inquiries.Domain         # Entities, Enums, Domain Events, Strongly-Typed IDs
+-- Wallow.Inquiries.Application    # Commands, Queries, Handlers, DTOs, Event Handlers
+-- Wallow.Inquiries.Infrastructure # EF Core, Repositories, Valkey Rate Limiting
+-- Wallow.Inquiries.Api            # Controllers, Request/Response Contracts
```

**Database Schema**: `inquiries` (PostgreSQL)

## Domain Entities

### Inquiry (Aggregate Root)

The primary entity representing a contact inquiry with project details.

**State Machine**:
```
New --> Reviewed --> Contacted --> Closed
```

All transitions are sequential; no skipping or backward transitions.

### InquiryComment (Aggregate Root)

Staff or external comments attached to an inquiry. Comments have an `IsInternal` flag to control visibility — internal comments are only visible to users with the `InquiriesRead` permission.

## Enums

| Enum | Values |
|------|--------|
| `InquiryStatus` | New, Reviewed, Contacted, Closed |
| `ProjectType` | WebApplication, MobileApplication, ApiIntegration, Consulting, Other |
| `BudgetRange` | Under5K, From5KTo15K, From15KTo50K, Over50K, NotSure |
| `Timeline` | Asap, OneToThreeMonths, ThreeToSixMonths, SixPlusMonths, Flexible |

## Commands

| Command | Description |
|---------|-------------|
| `SubmitInquiryCommand` | Submit a new inquiry |
| `UpdateInquiryStatusCommand` | Transition inquiry to a new status |
| `AddInquiryCommentCommand` | Add a comment to an inquiry |

## Queries

| Query | Returns |
|-------|---------|
| `GetInquiriesQuery` | All inquiries, optionally filtered by status |
| `GetInquiryByIdQuery` | Single inquiry by ID |
| `GetSubmittedInquiriesQuery` | Inquiries submitted by the current user |
| `GetInquiryCommentsQuery` | Comments for an inquiry (with internal visibility control) |

## Domain Events

| Event | Raised When |
|-------|-------------|
| `InquirySubmittedDomainEvent` | Inquiry created |
| `InquiryStatusChangedDomainEvent` | Status transitions |
| `InquiryCommentAddedDomainEvent` | Comment added |

## Integration Events

The contracts live in `Wallow.Shared.Contracts.Inquiries.Events`. The status command
uses the event returned by `Inquiry.TransitionTo`. The aggregate collects domain events
in memory. The [status outbox](Wallow.Inquiries.Infrastructure/Persistence/InquiryStatusOutbox.cs)
explicitly stores the tracked update, transition receipt and Wolverine deliveries together.
The event ID identifies the transition across retries. EF checks the original status
and submitter link. A stale writer receives HTTP 409 and must reload the inquiry.
Repeated or skipped transitions return 422.

The receipt records the submitter link at the time of the transition. The
[status reader](Wallow.Inquiries.Infrastructure/Services/InquiryStatusReader.cs) joins it
to the original submitted mailbox and current link under the owning tenant. Preserve
the transition table during an application rollback. Downgrade requires an empty table.

| Event | When |
|-------|------|
| `InquirySubmittedEvent` | Inquiry submitted (includes admin notification config) |
| `InquiryStatusChangedEvent` | Status changed |
| `InquiryCommentAddedEvent` | Comment added (includes submitter details for notifications) |

### Consumed Events

| Event | Handler | Purpose |
|-------|---------|---------|
| `EmailVerifiedEvent` | `EmailVerifiedInquiryLinkHandler` | Associates previously unlinked inquiries with a user when their email is verified |

## API Endpoints

All endpoints require authentication. Base path: `/v1/inquiries`

| Method | Endpoint | Permission | Description |
|--------|----------|------------|-------------|
| `POST` | `/` | `InquiriesWrite` | Submit an inquiry |
| `GET` | `/` | `InquiriesRead` | List all inquiries (optional `?status=` filter) |
| `GET` | `/submitted` | Authenticated | Get current user's submitted inquiries |
| `GET` | `/{id}` | `InquiriesRead` or submitter | Get inquiry by ID |
| `PATCH` | `/{id}/status` | `InquiriesWrite` | Update inquiry status |
| `POST` | `/{id}/comments` | `InquiriesWrite` | Add a comment |
| `GET` | `/{id}/comments` | `InquiriesRead` or submitter | Get comments (internal comments hidden from submitters) |

## Configuration

The module uses the shared `DefaultConnection` connection string. Its schema is migrated inline only in the `Testing` environment; everywhere else `Wallow.MigrationService` applies migrations.

Optional configuration in `appsettings.json`:

| Key | Purpose | Default |
|-----|---------|---------|
| `Inquiries:AdminEmail` | Admin notification email | `admin@wallow.local` |
| `Inquiries:AdminUserIds` | List of admin user GUIDs for notifications | `[]` |

## Dependencies

| Project | Purpose |
|---------|---------|
| `Wallow.Shared.Kernel` | Base entities, strongly-typed IDs, multi-tenancy, Result pattern |
| `Wallow.Shared.Contracts` | Integration event definitions |
| `Wallow.Shared.Infrastructure.Core` | Cross-cutting infrastructure — tenant-aware persistence, caching, messaging ([README](../../Shared/Wallow.Shared.Infrastructure.Core/README.md)) |

## Testing

```bash
./scripts/run-tests.sh inquiries
```

## EF Core Migrations

```bash
dotnet ef migrations add MigrationName \
    --project api/src/Modules/Inquiries/Wallow.Inquiries.Infrastructure \
    --startup-project api/src/Wallow.Api \
    --context InquiriesDbContext
```

## Related Documentation

- [Backend development and testing](../../../README.md)
- Integration event catalogue: [`Wallow.Shared.Contracts/README.md`](../../Shared/Wallow.Shared.Contracts/README.md)
