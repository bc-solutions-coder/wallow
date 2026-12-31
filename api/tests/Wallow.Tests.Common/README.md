# Wallow.Tests.Common

Shared test infrastructure for Wallow integration tests.

## Components

### Fixtures

- **DatabaseFixture** (`Fixtures/DatabaseFixture.cs`): PostgreSQL 18 container via Testcontainers. Implements `IAsyncLifetime`.
- **RedisFixture** (`Fixtures/RedisFixture.cs`): Valkey 9 container via Testcontainers. Implements `IAsyncLifetime`.
- **PostgresContainerFixture** (`Fixtures/PostgresContainerFixture.cs`): Lower-level Postgres container fixture.

### Factories

- **WallowApiFactory** (`Factories/WallowApiFactory.cs`): Full API pipeline combining PostgreSQL and Valkey containers with `WebApplicationFactory<Program>`. Configures `TestAuthHandler`, replaces external service dependencies with fakes, and bootstraps an admin user for `SetupMiddleware`.

### Helpers

[TestAuthHandler](Helpers/TestAuthHandler.cs) uses the Identity cookie when the
request has neither an `Authorization` header nor an `access_token` query parameter.
Use a fresh `Factory.CreateClient()` for anonymous or `X-Api-Key` requests.
[WallowIntegrationTestBase](Bases/WallowIntegrationTestBase.cs) adds a synthetic
bearer token to its shared client. Sending both credentials returns 401.

- With a synthetic token, use `X-Test-User-Id` and `X-Test-Roles` to override
  the encoded user and roles. The fallback identity is an administrator.
- `X-Test-Tenant-Id` selects the organization. `X-Test-No-Organization: true`
  omits its claim. `X-Test-Global-Admin: true` adds the global administrator claim.
- `X-Test-Auth-Skip: true` delegates to real OpenIddict bearer validation.
- [API key lifecycle tests](../Wallow.Api.Tests/Integration/ModuleGatedPipelineTests.cs)
  exercise Identity's real PostgreSQL service.
- [Inquiry key tests](../Wallow.Api.Tests/Integration/Inquiries/InquiryApiKeyTests.cs)
  use the production tenant registration for the key's request and handler scopes.
  The test host's fallback tenant would otherwise hide the authenticated organization.

- **JwtTokenHelper** (`Helpers/JwtTokenHelper.cs`): Generates and parses test tokens in `test-token:{userId}:{roles}` format for `TestAuthHandler`.
- **TestConstants** (`Helpers/TestConstants.cs`): Fixed GUIDs for `AdminUserId`, `TestOrgId`, and `TestTenantId`.
- **LoggerAssertionExtensions** (`Helpers/LoggerAssertionExtensions.cs`): Assertion helpers for logger verification.

### Bases

- **WallowIntegrationTestBase** (`Bases/WallowIntegrationTestBase.cs`): Base class for integration tests using `WallowApiFactory`.
- **DbContextIntegrationTestBase** (`Bases/DbContextIntegrationTestBase.cs`): Base class for tests that work directly with a `DbContext`.

### Fakes

- **FakeUserManagementService**: No-op replacement for `IUserManagementService`
- **FakeUserQueryService**: Returns zero counts for `IUserQueryService`
- **NoOpHybridCache**: No-op replacement for `HybridCache`

## Configuration

`WallowApiFactory` sets these configuration values at startup:

| Key | Source |
|-----|--------|
| `ConnectionStrings:DefaultConnection` | Testcontainers PostgreSQL |
| `ConnectionStrings:Redis` | Testcontainers Valkey (with `allowAdmin=true`) |
| `OpenIddict:SigningCertPath` | Ephemeral self-signed certificate |
| `OpenIddict:EncryptionCertPath` | Ephemeral self-signed certificate |
| `AdminBootstrap:Email` | `admin@wallow.test` |

## Running Tests

This project provides helpers. The `shared` shorthand runs
`Wallow.Shared.Infrastructure.Tests`. To exercise the API fixture, run
`./scripts/run-tests.sh api integration` with Docker available. See the
[testing guide](../../../docs/development/testing.md) for other suites and filters.
