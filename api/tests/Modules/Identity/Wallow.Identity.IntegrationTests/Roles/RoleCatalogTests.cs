using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.Roles;

public sealed class RoleCatalogTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    [Fact]
    public async Task OnlyAuthorizedRequestsReadTheGlobalCatalogOnceAcrossOrganizations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RoleReadCounter counter = new();
        await using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.ConfigureDbContext<IdentityDbContext>(
                options => options.AddInterceptors(counter), ServiceLifetime.Singleton)));
        using HttpClient client = host.CreateClient();
        const string path = "/v1/identity/roles";
        int baseline = counter.Count;

        using HttpResponseMessage anonymous = await client.GetAsync(path, ct);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        counter.Count.Should().Be(baseline);
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", Guid.NewGuid().ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "user");
        using HttpResponseMessage denied = await client.GetAsync(path, ct);
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        counter.Count.Should().Be(baseline);

        client.DefaultRequestHeaders.Remove("X-Test-Roles");
        client.DefaultRequestHeaders.Add("X-Test-Roles", "admin");
        foreach (Guid tenant in new[] { Guid.NewGuid(), Guid.NewGuid() })
        {
            client.DefaultRequestHeaders.Remove("X-Test-Tenant-Id");
            client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", tenant.ToString());
            RoleResponse[]? roles = await client.GetFromJsonAsync<RoleResponse[]>(path, ct);
            roles.Should().NotBeNull();
            roles!.Select(role => role.Name).Should().BeEquivalentTo(["admin", "manager", "user"]);
            baseline++;
            counter.Count.Should().Be(baseline);
        }
    }

    private sealed class RoleReadCounter : DbCommandInterceptor
    {
        private int _reads;

        public int Count => Volatile.Read(ref _reads);

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            // Setup reads full role rows before authorization. Membership checks select names by ID.
            // The role catalog alone projects the name column across all roles.
            string sql = command.CommandText.Replace("\"", "", StringComparison.Ordinal);
            if (sql.Contains("FROM identity.roles ", StringComparison.Ordinal)
                && !sql.Contains("WHERE", StringComparison.OrdinalIgnoreCase)
                && result.FieldCount == 1 && result.GetName(0) == "name")
            {
                Interlocked.Increment(ref _reads);
            }

            return new(result);
        }
    }
}
