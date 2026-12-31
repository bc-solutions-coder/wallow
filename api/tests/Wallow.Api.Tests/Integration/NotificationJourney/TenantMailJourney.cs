using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Data;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

internal static class TenantMailJourney
{
    internal static async Task VerifyAsync(JourneyHost host, TenantId tenant, HttpClient sink, CancellationToken ct)
    {
        const string organization = "Journey Studio";
        const string client = "Studio Reports";
        WallowUser owner = WallowUser.Create("Owner", "One", "Owner+Studio@example.org", TimeProvider.System);
        WallowUser member = WallowUser.Create("New", "Member", "Member+Studio@example.org", TimeProvider.System);
        Guid platformOperator = Guid.NewGuid();
        Guid id;
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            IServiceProvider sp = scope.ServiceProvider;
            await sp.GetRequiredService<DefaultRoleSeeder>().SeedAsync();
            UserManager<WallowUser> users = sp.GetRequiredService<UserManager<WallowUser>>();
            foreach (WallowUser user in new[] { owner, member })
            {
                user.EmailConfirmed = true;
                (await users.CreateAsync(user)).Succeeded.Should().BeTrue();
            }

            // The service chooses the ID. Configure the fixture route before it publishes.
            IdentityDbContext db = sp.GetRequiredService<IdentityDbContext>();
            db.SavingChanges += (_, _) =>
            {
                if (db.ChangeTracker.Entries<Organization>().SingleOrDefault(e => e.State == EntityState.Added) is { } added)
                {
                    host.ActivateTenant(added.Entity.TenantId);
                }
            };
            id = await sp.GetRequiredService<IOrganizationService>().CreateOrganizationAsync(
                organization, creatorEmail: owner.Email, creatorUserId: owner.Id, ct: ct);
        }

        id.Should().NotBe(tenant.Value);
        TenantId created = TenantId.Create(id);
        await ExpectAsync("OrganizationCreated", $"Welcome to {organization}", owner.Email!);
        await RunAsync(async sp =>
        {
            await sp.GetRequiredService<IOrganizationService>().UpdateEnrollmentAsync(
                id, EnrollmentPolicy.RequestApproval, null, null, owner.Id, ct);
            EnrollmentOutcome outcome = await sp.GetRequiredService<IUserEnrollmentService>().EnrollAsync(member.Id, id, ct);
            outcome.Should().BeOfType<PendingApproval>();
        });
        await ExpectAsync("AccessRequested", $"Access request for {organization}", owner.Email!);
        await RunAsync(sp => sp.GetRequiredService<IInvitationService>().CreateInvitationAsync(member.Email!, owner.Id, ct));
        (Guid invitationOperation, string html) = await ExpectAsync(
            "InvitationCreated", "You've Been Invited to Join an Organization", member.Email!);

        // Use only the captured mail for redemption. An accepted invitation must stop authorizing a send.
        string url = WebUtility.HtmlDecode(html).Split('"').First(value =>
            value.StartsWith("https://auth.example.org/invitation?token=", StringComparison.Ordinal));
        string token = QueryHelpers.ParseQuery(new Uri(url).Query)["token"].ToString();
        string.IsNullOrEmpty(token).Should().BeFalse();
        await RunAsync(async sp =>
        {
            await sp.GetRequiredService<IInvitationService>().AcceptInvitationAsync(token, member.Id, ct);
            (await sp.GetRequiredService<IIdentityMailReader>().FindAsync(invitationOperation, ct)).Should().BeNull();
        });
        await ExpectAsync("OrganizationMemberAdded", "You've Been Added to an Organization", member.Email!);
        await RunAsync(sp => sp.GetRequiredService<IUserManagementService>().AssignRoleAsync(
            member.Id, id, "admin", owner.Id, ct));
        await ExpectAsync("UserRoleChanged", "Your Role Has Been Updated", member.Email!);
        await RunAsync(sp => sp.GetRequiredService<IOrganizationService>().RemoveMemberAsync(id, member.Id, owner.Id, ct));
        await ExpectAsync("OrganizationMemberRemoved", "You have been removed from an organization", member.Email!);

        string clientId = string.Empty;
        await RunAsync(async sp =>
        {
            OrganizationClientRegistrationResult result = await sp.GetRequiredService<IOrganizationClientService>()
                .RegisterAsync(id, new RegisterClientInput(RegisteredClientKind.ServiceAccount, client,
                    new ClientConfigurationInput([], [], null, [])), new ClientActorContext(owner.Id, null), ct);
            clientId = result.Client.ClientId;
        });
        await RunAsync(async sp =>
        {
            OrganizationClientDto? suspended = await sp.GetRequiredService<IOrganizationClientService>().SuspendByPlatformAsync(
                id, clientId, "Retiring this client", new ClientActorContext(platformOperator, null), ct);
            suspended.Should().NotBeNull();
        });
        await ExpectAsync("ClientSuspendedByPlatform", $"{client} has been suspended by the platform", owner.Email!);
        await RunAsync(sp => sp.GetRequiredService<IOrganizationService>().SuspendByPlatformAsync(
            id, "Retiring this organization", platformOperator, ct));
        await ExpectAsync("OrganizationSuspendedByPlatform", $"{organization} has been suspended by the platform", owner.Email!);
        await RunAsync(sp => sp.GetRequiredService<IOrganizationService>().DeleteAsync(
            id, organization, platformOperator, true, ct));
        await ExpectAsync("OrganizationDeleted", $"{organization} has been deleted", owner.Email!);

        await RunAsync(async sp =>
        {
            NotificationsDbContext mail = sp.GetRequiredService<NotificationsDbContext>();
            (await mail.EmailOperations.CountAsync(ct)).Should().Be(9);
            (await mail.EmailMessages.CountAsync(ct)).Should().Be(9);
            (await mail.EmailOperations.IgnoreQueryFilters().AnyAsync(o => o.TenantId == tenant, ct)).Should().BeFalse();
        });

        async Task RunAsync(Func<IServiceProvider, Task> action)
        {
            await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
            using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(created);
            await action(scope.ServiceProvider);
        }

        async Task<(Guid Operation, string Html)> ExpectAsync(string purpose, string subject, string mailbox)
        {
            Guid operationId = Guid.Empty;
            await RunAsync(async sp =>
            {
                NotificationsDbContext mail = sp.GetRequiredService<NotificationsDbContext>();
                IQueryable<EmailOperation> operations = mail.EmailOperations.Where(o => o.Purpose == purpose);
                await NotificationJourneyTests.UntilAsync(
                    () => operations.AnyAsync(ct), $"No operation for {purpose}", ct);
                EmailOperation operation = await operations.SingleAsync(ct);
                operation.TenantId.Should().Be(created);
                operationId = operation.SourceId;
                IdentityMailReceipt? receipt = await sp.GetRequiredService<IIdentityMailReader>().FindAsync(operationId, ct);
                receipt.Should().NotBeNull();
                receipt!.Purpose.Should().Be(purpose);
                receipt.TenantId.Should().Be(id);
                receipt.Recipients.Should().Equal(mailbox);
                receipt.Managed.Should().BeTrue();
                IQueryable<EmailMessage> messages = mail.EmailMessages.Where(m => m.OperationId == operation.Id);
                await NotificationJourneyTests.UntilAsync(
                    () => messages.AnyAsync(m => m.Status == EmailStatus.Accepted, ct), $"No acceptance for {purpose}", ct);
                (await messages.SingleAsync(ct)).RetryCount.Should().Be(1);
            });

            using JsonDocument data = JsonDocument.Parse(await sink.GetStringAsync("messages", ct));
            string messageId = data.RootElement.GetProperty("messages").EnumerateArray()
                .Single(m => m.GetProperty("Subject").GetString() == subject).GetProperty("ID").GetString()!;
            using Stream raw = await sink.GetStreamAsync($"message/{messageId}/raw", ct);
            using MimeMessage delivered = await MimeMessage.LoadAsync(raw, ct);
            delivered.From.Mailboxes.Single().Address.Should().Be("notifications@example.org");
            delivered.To.Mailboxes.Single().Address.Should().Be(mailbox);
            delivered.HtmlBody.Should().NotBeNullOrEmpty();
            return (operationId, delivered.HtmlBody!);
        }
    }
}
