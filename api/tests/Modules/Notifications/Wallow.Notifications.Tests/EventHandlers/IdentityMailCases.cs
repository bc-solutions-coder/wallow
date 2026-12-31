using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

internal sealed record IdentityMailCase(IdentityMailReceipt Receipt, string Subject, string Text,
    Func<IIdentityMailDelivery, CancellationToken, Task> Receive)
{
    internal static IEnumerable<IdentityMailCase> All(Guid tenant, DateTimeOffset now)
    {
        Guid user = Guid.NewGuid();
        const string address = "Guest+Case@example.org";
        const string organization = "Research & Test";
        string[] team = [address, "Other@example.org", address];
        DateTime deadline = now.UtcDateTime.AddHours(1);
        string dashboard = $"https://web.example.org/dashboard/organizations/{tenant}";

        IdentityMailCase Case<T>(T source, Guid? owner, string subject, string text,
            Func<T, IIdentityMailDelivery, CancellationToken, Task> receive, string[]? recipients = null)
            where T : IntegrationEvent =>
            new(new IdentityMailReceipt(source.EventId, typeof(T).Name[..^5], owner, deadline, source,
                recipients ?? [address], user), subject, text, (service, ct) => receive(source, service, ct));

        yield return Case(new MagicLinkRequestedEvent
        {
            UserId = user,
            Email = address,
            Token = "a+b=",
            ReturnUrl = "/dashboard?a=b&c=d",
            ClientId = "internal/client"
        }, null, "Your Magic Link", "magicLinkToken=a%2Bb%3D&amp;returnUrl=%2Fdashboard%3Fa%3Db%26c%3Dd&amp;client_id=internal%2Fclient",
            MagicLinkRequestedNotificationHandler.Handle);
        yield return Case(new OtpCodeRequestedEvent { UserId = user, Email = address, Code = "001234" },
            null, "Your Login Code", "001234", OtpCodeRequestedNotificationHandler.Handle);
        yield return Case(new EmailVerificationRequestedEvent
        {
            UserId = user,
            Email = address,
            FirstName = "<user>",
            VerifyUrl = "https://auth.example.org/verify?token=abc&user=x"
        }, null, "Verify your email address", "verify?token=abc&amp;user=x", EmailVerificationNotificationHandler.Handle);
        yield return Case(new PasswordResetRequestedEvent
        {
            UserId = user,
            Email = address,
            ResetToken = "abc",
            ResetUrl = "https://auth.example.org/reset?token=abc"
        }, null, "Password Reset Request", "reset?token=abc", PasswordResetNotificationHandler.Handle);
        yield return Case(new PasswordChangedEvent { UserId = user, Email = address, FirstName = "guest" },
            null, "Your Password Has Been Changed", "https://auth.example.org", PasswordChangedNotificationHandler.Handle);
        yield return Case(new EmailVerifiedEvent
        {
            UserId = user,
            Email = address,
            FirstName = "<user>",
            LastName = "{{Email}}"
        }, null, "Welcome to Wallow", "&lt;user&gt;", EmailVerifiedNotificationHandler.Handle);
        yield return Case(new InvitationCreatedEvent
        {
            InvitationId = Guid.NewGuid(),
            TenantId = tenant,
            Email = address,
            Token = "a+b&c",
            ExpiresAt = deadline
        }, tenant, "You've Been Invited to Join an Organization", "invitation?token=a%2Bb%26c", InvitationCreatedNotificationHandler.Handle);
        yield return Case(new OrganizationCreatedEvent
        {
            TenantId = tenant,
            OrganizationId = tenant,
            Name = organization,
            CreatorEmail = address,
            CreatorUserId = user
        }, tenant, $"Welcome to {organization}", "Research &amp; Test", OrganizationCreatedNotificationHandler.Handle);
        yield return Case(new OrganizationMemberAddedEvent
        {
            TenantId = tenant,
            OrganizationId = tenant,
            UserId = user,
            Email = address
        }, tenant, "You've Been Added to an Organization", "https://auth.example.org", OrganizationMemberAddedNotificationHandler.Handle);
        yield return Case(new OrganizationMemberRemovedEvent
        {
            TenantId = tenant,
            OrganizationId = tenant,
            UserId = user,
            Email = address
        }, tenant, "You have been removed from an organization", tenant.ToString(), OrganizationMemberRemovedNotificationHandler.Handle);
        yield return Case(new UserRoleChangedEvent
        {
            UserId = user,
            Email = address,
            TenantId = tenant,
            OldRole = "User",
            NewRole = "<Admin>"
        }, tenant, "Your Role Has Been Updated", "&lt;Admin&gt;", UserRoleChangedNotificationHandler.Handle);
        yield return Case(new AccessRequestedEvent
        {
            TenantId = tenant,
            OrganizationName = organization,
            RequesterUserId = user,
            RequesterEmail = address,
            RequesterName = "<user>",
            RecipientEmails = team
        }, tenant, $"Access request for {organization}", dashboard, AccessRequestedNotificationHandler.Handle, team);
        yield return Case(new ClientSuspendedByPlatformEvent
        {
            OrganizationId = tenant,
            OrganizationName = organization,
            ActorId = user,
            ClientId = "test",
            ClientName = "Test client",
            Reason = "No <access>",
            RecipientEmails = team
        }, tenant, "Test client has been suspended by the platform", "No &lt;access&gt;", ClientPlatformSuspendedNotificationHandler.Handle, team);
        yield return Case(new OrganizationSuspendedByPlatformEvent
        {
            TenantId = tenant,
            OrganizationId = tenant,
            OrganizationName = organization,
            ActorId = user,
            Reason = "No <access>",
            RecipientEmails = team
        }, tenant, $"{organization} has been suspended by the platform", "No &lt;access&gt;", OrganizationPlatformSuspendedNotificationHandler.Handle, team);
        yield return Case(new OrganizationDeletedEvent
        {
            TenantId = tenant,
            OrganizationId = tenant,
            OrganizationName = organization,
            ActorId = user,
            RecipientEmails = team
        }, tenant, $"{organization} has been deleted", "https://web.example.org/dashboard/organizations", OrganizationDeletedNotificationHandler.Handle, team);
    }
}
