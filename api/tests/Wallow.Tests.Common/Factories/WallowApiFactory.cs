using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;
using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Application.Queries.IsSetupRequired;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Data;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Fakes;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Tests.Common.Factories;

public class WallowApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Give test hosts an unfrozen Serilog logger.
    static WallowApiFactory()
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Warning()
            .WriteTo.Console()
            .CreateLogger();
    }
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine")
        .WithDatabase("wallow_test")
        .WithUsername("test")
        .WithPassword("test")
        .WithCleanUp(true)
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("valkey/valkey:9.2.2-alpine")
        .WithCleanUp(true)
        .Build();

    private string _signingCertPath = string.Empty;
    private string _encryptionCertPath = string.Empty;

    public async ValueTask InitializeAsync()
    {
        // Replace the shared logger before starting this fixture.
        await Log.CloseAndFlushAsync();
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Warning()
            .WriteTo.Console()
            .CreateLogger();

        await Task.WhenAll(
            _postgres.StartAsync(),
            _redis.StartAsync());

        // Modules capture these settings during host creation, before the later configuration override.
        // Fixtures share process environment variables; consuming assemblies must disable collection parallelization.
        string redisConnection = _redis.GetConnectionString() + ",allowAdmin=true";
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _postgres.GetConnectionString());
        Environment.SetEnvironmentVariable("ConnectionStrings__Redis", redisConnection);

        // The Testing environment uses configured OpenIddict certificates.
        const string certPassword = "test";
        _signingCertPath = GenerateEphemeralCert("CN=WallowTestSigning", certPassword);
        _encryptionCertPath = GenerateEphemeralCert("CN=WallowTestEncryption", certPassword);
        Environment.SetEnvironmentVariable("OpenIddict__SigningCertPath", _signingCertPath);
        Environment.SetEnvironmentVariable("OpenIddict__SigningCertPassword", certPassword);
        Environment.SetEnvironmentVariable("OpenIddict__EncryptionCertPath", _encryptionCertPath);
        Environment.SetEnvironmentVariable("OpenIddict__EncryptionCertPassword", certPassword);

        // Set these before host creation as well. Short leeway keeps replay tests fast;
        // a five-day fallback distinguishes it from an explicit seven-day client setting.
        Environment.SetEnvironmentVariable("OpenIddict__RefreshTokenReuseLeewaySeconds", "2");
        Environment.SetEnvironmentVariable("OpenIddict__RefreshTokenLifetimeDays", "5");
    }

    // Allow derived fixtures to extend cleanup through IAsyncLifetime.
    public override async ValueTask DisposeAsync()
    {
        Console.WriteLine("[WallowApiFactory] DisposeAsync called");

        // Stop background services before removing their containers.
        try
        {
            IHost? host = Services.GetService<IHost>();
            if (host is not null)
            {
                using CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await host.StopAsync(cts.Token);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WallowApiFactory] Host stop error: {ex.Message}");
        }


        try
        {
            await base.DisposeAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WallowApiFactory] Base dispose error: {ex.Message}");
        }


        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", null);
        Environment.SetEnvironmentVariable("ConnectionStrings__Redis", null);
        Environment.SetEnvironmentVariable("OpenIddict__SigningCertPath", null);
        Environment.SetEnvironmentVariable("OpenIddict__SigningCertPassword", null);
        Environment.SetEnvironmentVariable("OpenIddict__EncryptionCertPath", null);
        Environment.SetEnvironmentVariable("OpenIddict__EncryptionCertPassword", null);
        Environment.SetEnvironmentVariable("OpenIddict__RefreshTokenReuseLeewaySeconds", null);
        Environment.SetEnvironmentVariable("OpenIddict__RefreshTokenLifetimeDays", null);


        DeleteFileSafely(_signingCertPath);
        DeleteFileSafely(_encryptionCertPath);


        Console.WriteLine("[WallowApiFactory] Disposing containers...");
        await DisposeContainerSafelyAsync(_postgres, "postgres");
        await DisposeContainerSafelyAsync(_redis, "redis");
        GC.SuppressFinalize(this);
        Console.WriteLine("[WallowApiFactory] Containers disposed");
    }

    private static async Task DisposeContainerSafelyAsync(IAsyncDisposable container, string name)
    {
        try
        {
            await container.DisposeAsync();
            Console.WriteLine($"[WallowApiFactory] {name} disposed successfully");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WallowApiFactory] {name} dispose error: {ex.Message}");
        }
    }

    private static string GenerateEphemeralCert(string subjectName, string password)
    {
        using RSA rsa = RSA.Create(2048);
        CertificateRequest request = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 cert = request.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pfx");
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, password));
        return path;
    }

    private static void DeleteFileSafely(string path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best effort cleanup
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            // Add allowAdmin=true for Redis to enable FLUSHDB in tests
            string redisConnection = _redis.GetConnectionString() + ",allowAdmin=true";
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _postgres.GetConnectionString(),
                ["ConnectionStrings:Redis"] = redisConnection,
                ["OpenIddict:SigningCertPath"] = _signingCertPath,
                ["OpenIddict:SigningCertPassword"] = "test",
                ["OpenIddict:EncryptionCertPath"] = _encryptionCertPath,
                ["OpenIddict:EncryptionCertPassword"] = "test",
                // Bootstrap an admin user so SetupMiddleware does not block test requests with 503
                ["AdminBootstrap:Email"] = "admin@wallow.test",
                ["AdminBootstrap:Password"] = "Admin1234!",
                ["AdminBootstrap:FirstName"] = "Test",
                ["AdminBootstrap:LastName"] = "Admin",
                // Use a host-only cookie for localhost test requests.
                ["Authentication:CookieDomain"] = string.Empty,
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(options =>
                {
                    options.DefaultScheme = "Test";
                    options.DefaultAuthenticateScheme = "Test";
                    options.DefaultChallengeScheme = "Test";
                })
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });

            // Keep both kernel interfaces on the same scoped object. Background consumers
            // restore a persisted tenant through ITenantContextSetter before reading ITenantContext.
            services.AddScoped<ITenantContext>(sp =>
            {
                TenantContext tenant = sp.GetRequiredService<TenantContext>();
                if (tenant.IsResolved)
                {
                    return tenant;
                }

                IHttpContextAccessor httpContextAccessor = sp.GetRequiredService<IHttpContextAccessor>();
                string? tenantHeader = httpContextAccessor.HttpContext?.Request.Headers["X-Test-Tenant-Id"].FirstOrDefault();
                Guid tenantId = !string.IsNullOrEmpty(tenantHeader) && Guid.TryParse(tenantHeader, out Guid parsed)
                    ? parsed
                    : TestConstants.TestTenantId;

                tenant.TenantId = TenantId.Create(tenantId);
                tenant.TenantName = "Test Tenant";
                tenant.IsResolved = true;
                return tenant;
            });

            services.AddSingleton<IUserManagementService, FakeUserManagementService>();

            // Keep user search independent of database contents.
            services.AddSingleton<IUserQueryService, FakeUserQueryService>();

            // The test host runs setup seeding without the separate seeder process.
            services.AddScoped<ApiScopeSeeder>();
            services.AddHostedService<TestSeedHostedService>();
        });
    }

    /// <summary>
    /// Seeds roles and scopes, then bootstraps an admin when setup is required.
    /// </summary>
    private sealed class TestSeedHostedService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration) : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            IServiceProvider sp = scope.ServiceProvider;

            DefaultRoleSeeder roleSeeder = sp.GetRequiredService<DefaultRoleSeeder>();
            await roleSeeder.SeedAsync();

            // Populate the catalog used to validate client scopes.
            ApiScopeSeeder scopeSeeder = sp.GetRequiredService<ApiScopeSeeder>();
            await scopeSeeder.SeedAsync(sp.GetRequiredService<IdentityDbContext>(), cancellationToken);

            string? email = configuration["AdminBootstrap:Email"];
            string? password = configuration["AdminBootstrap:Password"];
            string? firstName = configuration["AdminBootstrap:FirstName"];
            string? lastName = configuration["AdminBootstrap:LastName"];

            if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password))
            {
                ISetupStatusChecker setupStatusChecker = sp.GetRequiredService<ISetupStatusChecker>();
                bool setupRequired = await setupStatusChecker.IsSetupRequiredAsync(cancellationToken);

                if (setupRequired)
                {
                    IBootstrapAdminService bootstrapAdminService = sp.GetRequiredService<IBootstrapAdminService>();
                    await bootstrapAdminService.EnsureRoleExistsAsync("admin", cancellationToken);
                    bool userExists = await bootstrapAdminService.UserExistsAsync(email, cancellationToken);
                    if (!userExists)
                    {
                        await bootstrapAdminService.CreateUserAsync(
                            email,
                            password,
                            firstName ?? string.Empty,
                            lastName ?? string.Empty,
                            cancellationToken);
                    }

                    await EnrollTestAdminAsync(sp, cancellationToken);
                }
            }
        }

        /// <summary>
        /// Adds an admin membership for the synthetic TestAuthHandler identity if absent.
        /// This identity differs from the user created by admin bootstrap.
        /// </summary>
        private static async Task EnrollTestAdminAsync(IServiceProvider sp, CancellationToken ct)
        {
            RoleManager<WallowRole> roleManager = sp.GetRequiredService<RoleManager<WallowRole>>();
            WallowRole? adminRole = await roleManager.FindByNameAsync("admin");
            if (adminRole is null)
            {
                return;
            }

            IdentityDbContext db = sp.GetRequiredService<IdentityDbContext>();
            TimeProvider time = sp.GetRequiredService<TimeProvider>();
            TenantId tenantId = TenantId.Create(TestConstants.TestTenantId);
            ProductId productId = ProductId.Create(TestConstants.TestProductId);
            if (await db.Tenants.FindAsync([tenantId], ct) is null)
            {
                Tenant tenant = Tenant.Create("Test tenant", "test-tenant", TestConstants.AdminUserId, time);
                db.Entry(tenant).Property(e => e.Id).CurrentValue = tenantId;
                db.Tenants.Add(tenant);
            }

            Product? product = await db.Products.FindAsync([productId], ct);
            if (product is null)
            {
                product = Product.CreateDefault(tenantId);
                db.Entry(product).Property(e => e.Id).CurrentValue = productId;
                db.Products.Add(product);
            }

            if (await db.Users.FindAsync([TestConstants.AdminUserId], ct) is null)
            {
                WallowUser user = WallowUser.Create("Test", "Admin", "test-actor@example.invalid", time);
                user.Id = TestConstants.AdminUserId;
                db.Users.Add(user);
            }

            IMembershipRepository memberships = sp.GetRequiredService<IMembershipRepository>();
            if (await memberships.GetAsync(TestConstants.AdminUserId, tenantId.Value, ct) is null)
            {
                Membership membership = Membership.Enroll(TestConstants.AdminUserId, tenantId, adminRole.Id, time);
                memberships.Add(membership);
                db.ProductAdmissions.Add(ProductAdmission.Grant(product, membership, "customer", TestConstants.AdminUserId, time));
            }

            await db.SaveChangesAsync(ct);
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
