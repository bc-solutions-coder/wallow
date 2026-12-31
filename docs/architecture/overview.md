# How Wallow organizes the API

Wallow draws on [FullStackHero’s architecture](https://fullstackhero.net/docs/architecture/).
Both APIs are **modular monoliths** organized into **vertical slices**. A module owns a
business capability and its data. A slice implements one operation within that module.
For operations with business rules, Wallow uses **A-Frame Architecture** to keep the
decision separate from the code that loads and saves data.

## Which module owns the change?

The [module registry](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs)
lists the five modules. Identity owns sign-in and API keys. Branding, Notifications,
Storage and Inquiries are [optional](../getting-started/configuration.md#module-flags).
The API hosts the enabled modules in one process. Each module builds one runtime assembly
and owns its PostgreSQL schema and migrations.

For example, Inquiries decides when an inquiry can close. Notifications decides who
should hear about it and which channels to use. They share the `InquiryStatusChangedEvent`
record in `Wallow.Inquiries.Contracts`. Neither module needs access to the other's tables.

Use a [public contract](messaging.md) when crossing a module boundary. Wallow uses
`Wallow.Shared.Contracts` for shared interfaces, messages and events. A module can
also publish its own contracts project, as Inquiries does. Keep runtime references,
EF contexts and domain entities private to the owning module.

## Where does a feature live?

**Vertical Slice Architecture** groups code by operation. Open
[UpdateInquiryStatus](https://github.com/bc-solutions-coder/wallow/tree/main/api/src/Modules/Inquiries/Wallow.Inquiries/Features/UpdateInquiryStatus)
to find the partial controller action, request, command, validator, handler and event
mapper for `PATCH /v1/inquiries/{id}/status`. The corresponding
[feature tests](https://github.com/bc-solutions-coder/wallow/tree/main/api/tests/Modules/Inquiries/Wallow.Inquiries.Tests/Features/UpdateInquiryStatus)
mirror the same path.

Use `Features/{Operation}/` for ordinary operations. Identity groups operations by
resource, such as `Features/ApiKeys/CreateApiKey/`. Its [OpenIddict protocol endpoints](../adr/0001-identity-behind-the-oidc-seam.md)
stay separate.

Wallow uses partial MVC controllers. The controller root holds the shared route.
Each slice defines its own action in another file. Types in that folder can have
different C# namespaces. Those namespaces let
[architecture tests](../development/testing.md#architecture-tests) check dependencies
inside the runtime.

## How does a write work?

In [A-Frame Architecture](https://jeremydmiller.com/2023/07/19/a-frame-architecture-with-wolverine/),
a handler or service coordinates the domain and infrastructure. The domain can make
a decision without calling the database, HTTP server or message bus.

For an inquiry status change, the API checks permission, parses the status and sends
a command through Wolverine. The [handler](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Inquiries/Wallow.Inquiries/Features/UpdateInquiryStatus/UpdateInquiryStatusHandler.cs)
then coordinates three steps.

1. **Load.** Read the tracked inquiry through the module's tenant filter. If the
   inquiry is missing or belongs to another tenant, return a not-found result.
2. **Decide.** [`Inquiry.TransitionTo`](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Inquiries/Wallow.Inquiries/Domain/Entities/Inquiry.cs)
   enforces New → Reviewed → Contacted → Closed. It rejects invalid transitions.
   On success, it records the new status and raises a domain event.
3. **Commit.** Map the domain event to the public event. The
   [writer](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Inquiries/Wallow.Inquiries/Messaging/InquiryEventWriter.cs)
   runs the handler's status check under a row lock and saves the row and outgoing
   message in one PostgreSQL transaction. A competing change returns HTTP 422
   without publishing a second event.

A change to the allowed transitions belongs in the domain method and its
[unit tests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Modules/Inquiries/Wallow.Inquiries.Tests/Domain/Entities/InquiryStatusTransitionTests.cs).
Use the [HTTP integration tests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Api.Tests/Integration/Inquiries/InquiryHttpTests.cs)
to check tenant isolation, competing writes and event delivery.

## How much code does a slice need?

- **A simple read** can project directly from the module's EF context.
  [GetInquiries](module-creation.md#read-example) filters, sorts and selects rows
  without loading aggregates to make a business decision.
- **An operation that uses an existing service** can call it directly.
  [CreateApiKey](module-creation.md#identity-examples) uses Identity's key service.
- **A command or query dispatched through Wolverine** has one handler. Share
  reusable work through domain methods or services. Follow
  [handler isolation](messaging.md#handler-isolation) to keep transactions local.

See [Add a feature](module-creation.md#add-a-feature) for the file layout and
[Create a module](module-creation.md#create-a-module) for a new capability that
needs its own data and public contracts.
