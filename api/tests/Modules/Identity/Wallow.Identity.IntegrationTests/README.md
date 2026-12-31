# Identity integration tests

Run this project from the repository root with Docker available and the solution restored.

```bash
./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration
```

The `identity` shorthand selects the unit test project. Use the
[testing guide](../../../../../docs/development/testing.md) for the solution-wide tiers.

[IdentityIntegrationTestBase](IdentityIntegrationTestBase.cs) shares a
[WallowApiFactory](../../../Wallow.Tests.Common/README.md) with the Identity collection.
It uses PostgreSQL and Valkey containers and seeds users and OAuth clients through
[IdentityFixture](IdentityFixture.cs). The base client sends a synthetic bearer token.
Use the fixture's documented authentication options when exercising real tokens.

- [Scope catalog](Scopes/ApiScopesTests.cs) checks listing and category filtering over
  HTTP. See the [scope unit tests](../Wallow.Identity.Tests/Features/Scopes/GetApiScopes/)
  for the controller and query paths.
- [API key lifecycle](ApiKeys/ApiKeyLifecycleTests.cs) checks Identity persistence,
  organization and owner boundaries, expiry, usage and revocation. The
  [creation unit tests](../Wallow.Identity.Tests/Features/ApiKeys/CreateApiKey/) cover
  the action's validation and permission checks. The
  [API pipeline suite](../../../Wallow.Api.Tests/Integration/ModuleGatedPipelineTests.cs)
  also issues and uses a key over HTTP.
- [Organization deletion](Organizations/OrganizationDeletionTests.cs) verifies key
  revocation for the deleted organization while another organization's keys remain usable.
- [OAuth flows](OAuth2/) cover consent, client credentials, organization selection,
  access tokens and refresh. See [service account tests](OAuth2/ServiceAccountFlowTests.cs).
- [Resilience](Resilience/) uses WireMock to control upstream responses.
