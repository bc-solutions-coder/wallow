using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Data;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Modules.Registry;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

internal sealed class JourneyHost(TenantId tenant, bool identity = false, bool pilot = false) : WebApplicationFactory<Program>
{
    private static readonly string[] _tenantPurposes =
    [
        "OrganizationCreated", "OrganizationMemberAdded", "OrganizationMemberRemoved",
        "UserRoleChanged", "AccessRequested", "OrganizationSuspendedByPlatform",
        "ClientSuspendedByPlatform", "OrganizationDeleted", "InvitationCreated"
    ];

    private static readonly string[] _platformPurposes =
    [
        "MagicLinkRequested", "OtpCodeRequested", "EmailVerificationRequested",
        "PasswordResetRequested", "EmailVerified", "PasswordChanged"
    ];

    private readonly System.Collections.Concurrent.ConcurrentDictionary<TenantId, byte> _identityOwners = new();

    // Add the generated organization to the test gateway's allowlist before its creation event.
    internal void ActivateTenant(TenantId owner)
    {
        _identityOwners.TryAdd(owner, 0);
        Services.GetRequiredService<IOptionsMonitorCache<ManagedEmailOptions>>().TryRemove(Options.DefaultName);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.UseSetting("Inquiries:AdminEmail", "Team+Case@example.org");
        if (identity)
        {
            builder.UseSetting("Notifications:ManagedEmail:IdentityEnabled", "true");
            builder.UseSetting("AuthUrl", "https://auth.example.org");
            builder.UseSetting("ServiceUrls:AuthUrl", "https://auth.example.org");
            builder.UseSetting("Branding:AppName", "Wallow");
        }
        builder.ConfigureTestServices(services =>
        {
            // Hangfire also shuts down between real worker processes in a constrained test container.
            services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromMinutes(3));
            if (!identity)
            {
                // Supply test credentials only. Keep permission expansion, authorization,
                // tenant resolution, durable messaging and all application services intact.
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "Journey";
                    options.DefaultChallengeScheme = "Journey";
                    options.DefaultForbidScheme = "Journey";
                }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Journey", _ => { });
            }
            services.Configure<ManagedEmailOptions>(options =>
            {
                options.IdentityEnabled = identity;
                if (identity)
                {
                    foreach (TenantId owner in _identityOwners.Keys)
                    {
                        foreach (string purpose in _tenantPurposes)
                        {
                            bool optional = purpose is "OrganizationCreated" or "OrganizationMemberAdded";
                            AddRoute(purpose, optional ? EmailPolicy.Preference : EmailPolicy.Required, optional ? purpose : null, owner);
                        }
                    }
                    foreach (string purpose in _platformPurposes)
                    {
                        options.PlatformRoutes.Add(new EmailRoute
                        {
                            Purpose = purpose,
                            SenderProfile = "identity",
                            Policy = EmailPolicy.Required,
                            Enabled = true,
                            Revision = "journey",
                            Origin = "https://probe",
                            ConfigurationKey = "wallowtest",
                            Tag = "email",
                            Username = "wallow",
                            Password = Environment.GetEnvironmentVariable("APPRISE_TEST_SENDER_PASSWORD")!
                        });
                    }
                }
                options.EnqueueEnabled = true;
                options.DispatchEnabled = true;
                AddRoute("InquiryStatusChanged", EmailPolicy.Guest, null);
                if (pilot)
                {
                    return;
                }

                AddRoute("InquiryStatusChanged", EmailPolicy.Preference, "InquiryStatusChanged");
                AddRoute("InquirySubmitted", EmailPolicy.Required, null);
                AddRoute("InquiryCommentAdded", EmailPolicy.Guest, null);
                AddRoute("InquiryCommentAdded", EmailPolicy.Preference, "InquiryComment");

                void AddRoute(string purpose, EmailPolicy policy, string? type, TenantId? identityOwner = null)
                {
                    options.Routes.Add(new EmailRoute
                    {
                        TenantId = (identityOwner ?? tenant).Value,
                        Purpose = purpose,
                        SenderProfile = identityOwner is null ? "inquiries" : "identity",
                        Policy = policy,
                        NotificationType = type,
                        Enabled = true,
                        Revision = "journey",
                        Origin = pilot ? "https://gateway.example.test:8443" : "https://probe",
                        ConfigurationKey = "wallowtest",
                        Tag = "email",
                        Username = "wallow",
                        Password = pilot
                            ? File.ReadAllText("/fixture/sender")
                            : Environment.GetEnvironmentVariable("APPRISE_TEST_SENDER_PASSWORD")!
                    });
                }
            });
        });
    }

    public async Task SeedAsync(Organization owner, Organization other, WallowUser user, CancellationToken ct)
    {
        await WallowModules.RunTestMigrationsAsync(Services, WallowModuleRegistry.All);
        using IServiceScope scope = Services.CreateScope();
        IServiceProvider sp = scope.ServiceProvider;
        await sp.GetRequiredService<DefaultRoleSeeder>().SeedAsync();
        IdentityDbContext db = sp.GetRequiredService<IdentityDbContext>();
        db.AddRange(owner, other, user);
        await db.SaveChangesAsync(ct);
        WallowRole admin = db.Roles.Single(role => role.Name == "admin");
        db.Add(Membership.Enroll(user.Id, owner.Id, admin.Id, TimeProvider.System));
        await db.SaveChangesAsync(ct);
    }

    public HttpClient As(TenantId org, string scopes, Guid? user = null)
    {
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer journey");
        client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", org.Value.ToString());
        client.DefaultRequestHeaders.Add("X-Test-User-Id", (user ?? Guid.NewGuid()).ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "journey");
        client.DefaultRequestHeaders.Add("X-Test-Scopes", scopes);
        return client;
    }
}
