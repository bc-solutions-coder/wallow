# AsyncAPI Event Catalog

The development API generates an [AsyncAPI 3.0](https://www.asyncapi.com/) catalog
from public event contracts and the enabled handler assemblies. Use it to examine
schemas and trace consumers. Check actual publication and delivery with the
[event inventory and integration tests](../architecture/messaging.md#event-catalog).

## Accessing the Event Catalog

Three dev-only endpoints are available when running in the `Development` environment:

| Endpoint | Content-Type | Description |
|----------|--------------|-------------|
| `http://localhost:5001/asyncapi` | `text/html` | Interactive viewer (AsyncAPI React component) |
| `http://localhost:5001/asyncapi/v1.json` | `application/json` | Raw AsyncAPI 3.0 JSON specification |
| `http://localhost:5001/asyncapi/v1/flows` | `text/plain` | Mermaid diagram of event flows between modules |

These endpoints are excluded from OpenAPI/Scalar documentation and are not available in staging or production.

---

## Interactive Viewer

Open `http://localhost:5001/asyncapi` for the `@asyncapi/react-component` viewer.
Each event type has its own channel. The viewer shows payload schemas and the
publisher and subscriber operations inferred by the generator.

## Event Flow Diagrams

Fetch a Mermaid flowchart of declared events and discovered consumers. Paste
the result into a Mermaid renderer to visualize the relationships.

```bash
curl http://localhost:5001/asyncapi/v1/flows
```

The output is a `flowchart LR` diagram with modules as nodes and events as labeled edges.

---

## JSON Specification

Inspect the generated contracts or compare the JSON across two revisions.

```bash
curl http://localhost:5001/asyncapi/v1.json | jq .
```

---

## How It Works

At startup, [MapAsyncApiEndpoints](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Extensions/AsyncApiEndpointExtensions.cs)
takes the API host, `Wallow.Shared.Infrastructure` and each enabled module's handler
assemblies. [PublicEventContracts](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Modules.Registry/PublicEventContracts.cs)
supplies declarations from `Wallow.Shared.Contracts` and `Wallow.Inquiries.Contracts` separately.
A disabled module contributes no handler assemblies, but its event contracts can still appear.

[EventFlowDiscovery](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Infrastructure/AsyncApi/EventFlowDiscovery.cs)
uses these rules.

- Each concrete `IIntegrationEvent` type contributes an event. The namespace
  `Wallow.Shared.Contracts.Inquiries.Events` supplies the source label `Inquiries`.
  This label does not prove a specific code path publishes the event.
- An ordinary consumer needs a public static or instance `Handle` or `HandleAsync`
  method with that exact event type as the first parameter. The generator gets
  the consumer label from the handler namespace. Wallow uses the singular `Handler`
  or `Consumer` suffix, the `IWolverineHandler` marker, or `[WolverineHandler]`.
  Plural names such as `EmailChangeHandlers` need explicit registration.
  The scanner omits classes and methods marked `[WolverineIgnore]`.
- For sagas, the scanner also checks public static `Start` and public instance
  `Handle` and `HandleAsync` methods.

[AsyncApiDocumentGenerator](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Infrastructure/AsyncApi/AsyncApiDocumentGenerator.cs)
builds channels and operations. Its AMQP fanout bindings are generated metadata.
Wallow runs [Wolverine local queues](../architecture/messaging.md#transport-and-durability)
with PostgreSQL message storage. The catalog does not provide a broker address
for external subscribers.

## Adding New Events

Follow the [integration event conventions](../architecture/messaging.md#integration-events).
Restart the API to refresh the catalog, check the generated payload and test the
intended consumer.

## Troubleshooting

- **Endpoints return 404.** Check that the API host runs in `Development` and that
  you used the API address from [local services](../getting-started/developer-guide.md#local-services).
- **An event is missing.** Check that its assembly is included and that it is a
  concrete implementation of `IIntegrationEvent`. Restart after changing contracts.
- **A consumer is missing.** Check module flags, `HandlerAssemblies` and the
  method signature. For example, `ClientBrandingUpdatedEvent` should have two Identity
  consumers, `AuthAuditEventHandlers.Handle` and `ClientBrandingUpdatedHandler.HandleAsync`.
  Compare with [handler discovery](../architecture/messaging.md#handlers) before changing a handler.
- **The viewer is blank.** Check whether the browser can load the React component
  from `unpkg.com` and fetch `/asyncapi/v1.json` at the site root.
