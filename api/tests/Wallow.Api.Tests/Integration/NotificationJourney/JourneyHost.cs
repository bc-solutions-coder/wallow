using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Data;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Modules.Registry;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

internal sealed class JourneyHost(TenantId tenant) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.ConfigureTestServices(services =>
        {
            // Supply test credentials only. Keep permission expansion, authorization,
            // tenant resolution, durable messaging and all application services intact.
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "Journey";
                options.DefaultChallengeScheme = "Journey";
                options.DefaultForbidScheme = "Journey";
            }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Journey", _ => { });
            services.Configure<ManagedEmailOptions>(options =>
            {
                options.EnqueueEnabled = true;
                options.DispatchEnabled = true;
                foreach (EmailPolicy policy in new[] { EmailPolicy.Guest, EmailPolicy.Preference })
                {
                    options.Routes.Add(new EmailRoute
                    {
                        TenantId = tenant.Value,
                        Purpose = "InquiryStatusChanged",
                        SenderProfile = "inquiries",
                        Policy = policy,
                        NotificationType = policy == EmailPolicy.Guest ? null : "InquiryStatusChanged",
                        Enabled = true,
                        Revision = "journey",
                        Origin = "https://probe",
                        ConfigurationKey = "wallowtest",
                        Tag = "email",
                        Username = "wallow",
                        Password = Environment.GetEnvironmentVariable("APPRISE_TEST_SENDER_PASSWORD")!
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

    public HttpClient As(TenantId org, string scopes)
    {
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer journey");
        client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", org.Value.ToString());
        client.DefaultRequestHeaders.Add("X-Test-User-Id", Guid.NewGuid().ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "journey");
        client.DefaultRequestHeaders.Add("X-Test-Scopes", scopes);
        return client;
    }
}
