# Inquiries

Start in [Features](Wallow.Inquiries/Features). Search for an operation by folder name or run
`scripts/wallow-navigate.py http inquiriesSubmitMutation` from the repository root.
Each folder is a vertical slice with one partial MVC action, a local request and a Wolverine handler.
The controller root owns the route, authorization and shared response mapping.
The C# namespaces stay stable across moves so existing clients and message routing keep working.

## Find an operation

All paths are relative to `/v1/inquiries`. Authentication and the active tenant apply to every operation.

| Method and path | Feature | Access and behavior |
|---|---|---|
| POST / | [SubmitInquiry](Wallow.Inquiries/Features/SubmitInquiry) | InquiriesWrite. The server derives the submitter. Returns 200 with status New. |
| GET / | [GetInquiries](Wallow.Inquiries/Features/GetInquiries) | InquiriesRead. Newest first. Unrecognized filter text leaves the list unfiltered. |
| GET /submitted | [GetSubmittedInquiries](Wallow.Inquiries/Features/GetSubmittedInquiries) | Only the current submitter's rows. Service accounts get an empty array. |
| GET /summaries | [GetInquirySummaries](Wallow.Inquiries/Features/GetInquirySummaries) | InquiriesRead. Bounded dashboard projection. |
| GET /submitted/summaries | [GetSubmittedInquirySummaries](Wallow.Inquiries/Features/GetSubmittedInquirySummaries) | Current submitter only. No user or a service account gets an empty page. |
| GET /{id} | [GetInquiryById](Wallow.Inquiries/Features/GetInquiryById) | Reader or owner. Inaccessible and missing inquiries return 404. |
| PATCH /{id}/status | [UpdateInquiryStatus](Wallow.Inquiries/Features/UpdateInquiryStatus) | InquiriesWrite. An illegal transition returns 422. A stale writer gets 409. |
| GET /{id}/comments | [GetInquiryComments](Wallow.Inquiries/Features/GetInquiryComments) | Readers see all comments, oldest first. Owners see public comments. Others receive 404. |
| POST /{id}/comments | [AddInquiryComment](Wallow.Inquiries/Features/AddInquiryComment) | InquiriesWrite and a parent in the current tenant. Returns 201 and a Location header. |

## Page through inquiries

Request `GET /v1/inquiries/summaries?status=New&limit=25`. The submitted route takes the
same parameters. The response contains only the fields needed for a row. For a single result
the response looks like this.

```json
{
  "items": [
    { "id": "21cac51b-b083-4297-aac7-b01c7b1dc070", "name": "Example", "company": null, "status": "New", "createdAt": "2026-10-01T10:00:00Z" }
  ],
  "nextCursor": null
}
```

The default limit is 25, with a range of 1–100. Pass a non-null `nextCursor` as `cursor`
and repeat the same status. Each request rechecks access, tenant and submitter. Status accepts
New, Reviewed, Contacted or Closed without regard to case. Invalid input returns a 400 validation
problem. An expired cursor requires a fresh first page. Avoid logging the cursor.

[The shared projection](Wallow.Inquiries/Models/InquirySummaryProjection.cs) orders by creation time
then ID, both descending, and reads one extra row to find the end. The list is live. Inserts ahead of
the cursor appear on refresh. A row that leaves a status filter disappears on the next read.
[The cursor](Wallow.Inquiries/Http/InquiryCursor.cs) uses the host’s shared Data Protection key ring
for 15 minutes. Keep previous keys through rotation and share the same application name and store
on all replicas. A cursor cannot move between callers, tenants, filters or lists.

Deploy the API on **every replica before Web**. The dashboard uses the generated SDK and the same
scoped query options for server rendering and hydration. It refetches loaded pages after changes
or a stream reconnect. Both original array routes still return full results. For rollback, restore
the old Web reader first and retain the additive routes until consumers have switched back.

## Change a rule or a query

[Inquiry.TransitionTo](Wallow.Inquiries/Domain/Entities/Inquiry.cs) owns the sequence
New → Reviewed → Contacted → Closed. Repeated, skipped and backward transitions fail.
Before committing a status change, the handler locks the tenant’s inquiry row and checks that
the stored status still matches the one used for the transition. This check runs inside the
outbox transaction on each database retry. A competing change that has already advanced the
status or linked a submitter returns 409 and publishes no second fact. Reload before retrying.
A repeated transition submitted after the change still returns 422.

The validator handles request shape. A handler that needs another operation's business rule calls the domain method.

Use [GetInquiries](Wallow.Inquiries/Features/GetInquiries/GetInquiriesHandler.cs) for a read.
The scoped context supplies tenant filters. Apply predicates before projection and keep reads untracked.
Use an HTTP response type when the internal DTO includes private data such as a submitter IP address.

[UpdateInquiryStatus](Wallow.Inquiries/Features/UpdateInquiryStatus/UpdateInquiryStatusHandler.cs)
illustrates [A-Frame Architecture](../../../../docs/architecture/overview.md#how-does-a-write-work).
The handler loads tracked state, calls `Inquiry.TransitionTo` and maps its fact once.
The domain method can be [tested in isolation](../../../tests/Modules/Inquiries/Wallow.Inquiries.Tests/Domain/Entities/InquiryStatusTransitionTests.cs).
The handler delegates persistence and publication to the writer.

## Follow an event

[InquiryEventWriter](Wallow.Inquiries/Messaging/InquiryEventWriter.cs) enrolls the scoped context in
the Wolverine outbox. It commits the row and outgoing work in one PostgreSQL transaction, then
flushes delivery. The three command handlers opt out of automatic transaction middleware to avoid
a second commit. Each mapper preserves the fact's event ID and occurrence time. The tenant travels
in the Wolverine header and the event body. Each write stores a receipt with its original
event ID in the same transaction. The [reader](Wallow.Inquiries/Services/InquiryStatusReader.cs)
checks the committed state under the owning tenant before Notifications can deliver email or SSE.
A later account link can veto public comment and status email but cannot redirect either message.
Keep the receipt tables during rollback. Their downgrade requires empty tables.

If the commit acknowledgement times out, EF checks PostgreSQL’s transaction ID with
`pg_xact_status` before deciding whether to retry. A confirmed commit proceeds to dispatch.
After a rollback, the writer clears Wolverine’s buffered copies before retrying. An unknown
outcome stops automatic replay because another attempt could insert a second row. Status
changes read the transaction ID with the row lock. Submissions and comments use one extra
scalar query per attempt. If the final dispatch fails, Wolverine can recover the durable
envelopes without replaying the command. A second HTTP request is still a new command.

[Contracts/Events](Wallow.Inquiries.Contracts/Events) owns the three public records. They keep
the v1 namespace `Wallow.Shared.Contracts.Inquiries.Events`. When Notifications is enabled,
submission has three handlers, status changes have two and comments have three. These counts
describe subscriptions. Individual channels can skip work, such as email for internal comments.
The runtime does not promise catch-up for a subscriber disabled when a message was published.

Run `scripts/wallow-navigate.py message InquiryCommentAddedEvent` to locate the mapper, publishing
command and subscribers. The incoming [EmailVerifiedEvent handler](Wallow.Inquiries/EventHandlers/Identity/EmailVerifiedInquiryLinkHandler.cs)
links only unclaimed rows for the verified address in a resolved tenant. It uses Wolverine's normal EF transaction.

## Verify a change

The module flag is `FeatureManagement:Modules.Inquiries`. The runtime reads `Inquiries:AdminEmail`
and `Inquiries:AdminUserIds` for submission alerts. Wallow.MigrationService owns the `inquiries`
schema and its migration history. The original EF snapshot and migrations live in [Migrations](Wallow.Inquiries/Migrations).

```sh
./scripts/run-tests.sh inquiries
./scripts/run-tests.sh inquiries integration
./scripts/run-tests.sh arch
./scripts/run-tests.sh api integration
scripts/wallow-navigate.py check
```

Integration tests use disposable PostgreSQL and Valkey containers. Test changes to a feature in its
[matching test folder](../../../tests/Modules/Inquiries/Wallow.Inquiries.Tests/Features).
The [HTTP tests](../../../tests/Wallow.Api.Tests/Integration/Inquiries) cover the complete request-to-delivery path.
