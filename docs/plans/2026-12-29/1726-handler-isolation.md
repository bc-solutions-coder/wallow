**status: completed**

# Keep Wolverine handlers independent

All 21 consumers now call scoped channel services. The three internal send commands and
their handlers had no independent callers and were removed. The services validate typed
inputs before any side effects. Push delivery and scheduled retries remain asynchronous.
The [messaging rule](../../architecture/messaging.md#handler-isolation) is enforced by
`HandlerIsolationTests` with no exceptions.

The migration was implemented in one local change across the six groups below, so no temporary
forwarding handlers were needed. The original sequence is retained for context.

## Verification results

The .NET 11 Release build passed with zero warnings or errors. Formatting passed for the
changed C# files. The fast suite passed 4,947 tests with three pre-existing EF Core in-memory
skips. All 419 integration tests passed, including handler code generation, independent
inquiry delivery and tenant-scoped welcome SMS persistence with the null provider.

## Starting point

Reviewed `cb295f9` on `main` with `net11.0`, SDK `11.0.101`, Wolverine 7.4.3 and xUnit v3.
All paths below are under `api/src/Modules/Notifications/Wallow.Notifications.Application`
unless noted. The migration checklist counts **callers**. There are 19 Wolverine
`InvokeAsync` sites because three callers share one helper.

| Work | Event handlers under `EventHandlers/` | Callers left after merge |
|---|---|---:|
| A. Email for accounts and sign-in | `EmailVerificationNotificationHandler`, `EmailVerifiedNotificationHandler`, `MagicLinkRequestedNotificationHandler`, `OtpCodeRequestedNotificationHandler`, `PasswordChangedNotificationHandler`, `PasswordResetNotificationHandler` | 15 |
| B. Email for membership and organizations | `AccessRequestedNotificationHandler`, `InvitationCreatedNotificationHandler`, `OrganizationCreatedNotificationHandler`, `OrganizationMemberAddedNotificationHandler`, `OrganizationMemberRemovedNotificationHandler`, `UserRoleChangedNotificationHandler` | 9 |
| C. Email for suspension and deletion | `ClientPlatformSuspendedNotificationHandler`, `OrganizationPlatformSuspendedNotificationHandler`, `OrganizationDeletedNotificationHandler` via `PlatformSuspensionEmails.SendAsync` | 6 |
| D. Email for inquiries | `InquiryCommentAddedNotificationHandler`, `InquiryStatusChangedNotificationHandler`, `InquirySubmittedNotificationHandler` | 3 |
| E. SMS | `UserRegisteredNotificationHandler` | 2 |
| F. In-app delivery | `InquiryCommentAddedInAppHandler`, `InquirySubmittedInAppHandler` | 0 |

## Target design

Event handlers decide **who receives what**. They keep recipient selection, early exits,
template rendering, link construction and logging. Each awaits its channel's application
service with a typed input and cancellation token. The service owns validation, preference
checks, tenant-scoped persistence and delivery. It has no handler or message bus dependency.

| Channel | Move behavior from | Proposed service and existing dependencies |
|---|---|---|
| Email | `SendEmailHandler` | `IEmailDeliveryService` uses `IEmailMessageRepository` and `IEmailService` |
| SMS | `SendSmsHandler` | `ISmsDeliveryService` uses `ISmsMessageRepository` and `ISmsProvider` |
| In-app | `SendNotificationHandler` | `IInAppNotificationService` uses `INotificationRepository` and the existing realtime `INotificationService` |

Keep interfaces and implementations under the respective `Channels/<channel>/` directories.
Register public scoped implementations in `Extensions/ApplicationExtensions.cs`. Keep only
Notifications persistence reachable from each chain. No changes to shared contracts, database
schema, controllers, push queues or Wolverine configuration are expected.

There are no independent production callers of the three send commands in this checkout.
Check again before deleting each command. If another branch introduces a genuine external entry
point, keep its command handler as a thin adapter to the service. Avoid a forwarding handler
whose only users have already migrated.

## Implementation sequence

1. **Keep the rule green.** Run `HandlerIsolationTests` in the existing fast architecture suite.
   Each current caller is allowed one inline invocation. Remove matching entries in every
   migration. A new caller, a second dispatch or an obsolete entry must fail the check.
   The test inspects compiled handler entry points, their constructors and same-assembly
   helpers. Review indirect dependencies through injected interfaces and external helpers
   separately. Static inspection cannot establish which implementations a container supplies.
2. **Prove the pattern with A.** First capture the existing email behavior in service tests.
   Extract the delivery implementation once. Until B–D land, keep `SendEmailHandler` calling
   that same implementation for remaining callers. Replace bus assertions in event tests with
   exact service inputs and call counts. Add missing coverage for magic links (including escaped
   return URL and client ID) and OTP codes. Check password reset and verification URLs.
3. **Finish email in B–D.** Test escaped invitation tokens, missing creator email, internal
   comments, zero recipients and multi-recipient ordering. Keep the shared URL logic in
   `PlatformSuspensionEmails`. Pass the service into its recipient loop or move the loop to a
   shared delivery method. A recorded provider failure lets the loop continue. An unhandled
   validation or persistence failure stops it. After D remove the unused email command and handler.
4. **Move E and F independently.** Preserve the missing-phone guard and SMS failure recording.
   For inquiries, keep the internal-comment and anonymous-submitter guards, action URL, source
   module and one notification per admin. Persist before realtime delivery. Retire each unused
   command and handler in the same change as its final caller.
5. **Close the migration.** Replace the temporary list with an unconditional empty assertion.
   Update the save-before-dispatch example in `api/CLAUDE.md`. Verify no send command,
   obsolete validator or bus mock remains for the migrated paths, then mark this plan completed.

## Acceptance checks for each channel

- Move the existing FluentValidation rules to the service input and run them explicitly before
  side effects. Wolverine only validates the outer event once the nested command is gone.
  Test invalid addresses, CR/LF in email headers, empty SMS fields and invalid in-app user,
  title or body. Preserve validation failure behavior and avoid duplicate validation in adapters.
- Preserve the ambient tenant, `TimeProvider` and the existing optional user/type preference
  checks. A disabled preference must cause no write or provider call. Do not silently add user
  or type values that would change delivery of transactional messages.
- For email and SMS, assert pending save → provider → status save on success and failure.
  Exercise a negative provider result, an exception and a failed save. Keep the existing email
  retry job independent. Avoid turning a recorded provider failure into a replay of the event.
- Run a real event through Wolverine with the Notifications module enabled. Verify the tenant,
  persisted side effects and sibling consumer independence. Confirm removing the nested invocation
  removes only its command-level telemetry. Keep the outer event trace.
- Keep the per-device `DeliverPushCommand` queue and its scheduled retry. They have separate
  delivery attempts. Do not use `PublishAsync` to disguise an inline dependency.

## Coordination and verification

Refresh from `origin/main` before starting each change. Recheck callers and current package
versions after rebasing. A–D share the email implementation. E and F can proceed independently
after the rule lands. Coordinate edits to the registration method and the temporary test list.
Keep SDK and package upgrades out of the migration changes.

Run from the repository root with the SDK selected by `api/global.json`. The test script
skips restore, so restore the solution first.

```sh
(cd api && dotnet restore Wallow.slnx)
./scripts/run-tests.sh arch
./scripts/run-tests.sh notifications
./scripts/run-tests.sh api integration
```

The last command requires Docker. In particular, `HandlerCodegenTests` must resolve every
chain and `MultipleHandlerSeparationTests` must still demonstrate independent delivery when
a sibling fails. Run the complete fast suite and the integration tier before closing the plan.
