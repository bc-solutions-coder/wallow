using System.Net;
using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Configuration;

namespace Wallow.Notifications.Infrastructure.Services;

internal sealed record RenderedMail(string Subject, string Body)
{
    public override string ToString() => "[Identity mail]";
}

public sealed class IdentityMailRenderer(IEmailTemplateService templates, IConfiguration configuration)
{
    private string Auth => WebOrigin(configuration["ServiceUrls:AuthUrl"] ?? configuration["AuthUrl"] ?? new ServiceUrlsOptions().AuthUrl);
    private string Web => WebOrigin(configuration["ServiceUrls:WebUrl"] ?? configuration["WebUrl"] ?? new ServiceUrlsOptions().WebUrl);
    private string App => WebOrigin(configuration["AppUrl"] ?? Auth);

    internal async Task<RenderedMail> RenderAsync(IdentityMailReceipt receipt, CancellationToken ct)
    {
        // Render only in the sending scope. The queue never stores the resulting body.
        Task<string> Render(string name, object model) => templates.RenderAsync(name, model, ct);
        return receipt.Event switch
        {
            MagicLinkRequestedEvent m => new("Your Magic Link",
                await Render("magiclink", new { m.Email, VerifyUrl = MagicLink(m) })),
            OtpCodeRequestedEvent m => new("Your Login Code",
                await Render("otpcode", new { m.Email, m.Code })),
            EmailVerificationRequestedEvent m => new("Verify your email address",
                await Render("emailverification", new { m.FirstName, VerifyUrl = Callback(m.VerifyUrl) })),
            PasswordResetRequestedEvent m => new("Password Reset Request",
                await Render("passwordreset", new { m.Email, ResetUrl = Callback(m.ResetUrl) })),
            InvitationCreatedEvent m => new("You've Been Invited to Join an Organization",
                await Render("invitation", new
                {
                    m.Email,
                    InvitationUrl = $"{Auth}/invitation?token={Uri.EscapeDataString(m.Token)}",
                    m.ExpiresAt
                })),
            EmailVerifiedEvent m => new($"Welcome to {configuration["Branding:AppName"] ?? "Wallow"}",
                await Render("welcomeemail", new { m.Email, m.FirstName, m.LastName, AppUrl = App })),
            PasswordChangedEvent m => new("Your Password Has Been Changed",
                await Render("passwordchanged", new { m.Email, m.FirstName, AppUrl = Auth })),
            OrganizationCreatedEvent m => new($"Welcome to {m.Name}",
                $"<p>Your organization '{WebUtility.HtmlEncode(m.Name)}' has been successfully created. You can now start configuring your workspace and inviting team members.</p>"),
            OrganizationMemberAddedEvent => new("You've Been Added to an Organization",
                await Render("organizationmemberadded", new { AppUrl = App })),
            OrganizationMemberRemovedEvent m => new("You have been removed from an organization",
                $"<p>Your access to organization {m.OrganizationId} has been revoked. If you believe this was done in error, please contact your organization administrator.</p>"),
            UserRoleChangedEvent m => new("Your Role Has Been Updated",
                $"<p>Your role has been changed from {WebUtility.HtmlEncode(m.OldRole)} to {WebUtility.HtmlEncode(m.NewRole)}. If you did not expect this change, please contact your administrator.</p>"),
            AccessRequestedEvent m => new($"Access request for {m.OrganizationName}",
                await Render("accessrequest", new { m.OrganizationName, m.RequesterName, m.RequesterEmail, ReviewUrl = Organization(m.TenantId) })),
            ClientSuspendedByPlatformEvent m => new($"{m.ClientName} has been suspended by the platform",
                await Render("clientplatformsuspended", new { m.ClientName, m.OrganizationName, m.Reason, OrganizationUrl = Organization(m.OrganizationId) })),
            OrganizationSuspendedByPlatformEvent m => new($"{m.OrganizationName} has been suspended by the platform",
                await Render("organizationplatformsuspended", new { m.OrganizationName, m.Reason, OrganizationUrl = Organization(m.TenantId) })),
            OrganizationDeletedEvent m => new($"{m.OrganizationName} has been deleted",
                await Render("organizationdeleted", new { m.OrganizationName, DashboardUrl = $"{Web}/dashboard/organizations" })),
            _ => throw new InvalidOperationException("Unknown Identity mail purpose.")
        };
    }

    private string Organization(Guid id) => $"{Web}/dashboard/organizations/{id}";

    private string MagicLink(MagicLinkRequestedEvent message)
    {
        string url = $"{Auth}/login?magicLinkToken={Uri.EscapeDataString(message.Token)}";
        if (!string.IsNullOrEmpty(message.ReturnUrl))
        {
            url += $"&returnUrl={Uri.EscapeDataString(message.ReturnUrl)}";
        }
        if (!string.IsNullOrEmpty(message.ClientId))
        {
            url += $"&client_id={Uri.EscapeDataString(message.ClientId)}";
        }
        return url;
    }

    private string Callback(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.UserInfo.Length == 0 &&
            uri.GetLeftPart(UriPartial.Authority) == new Uri(WebOrigin(configuration["AuthUrl"] ?? Auth)).GetLeftPart(UriPartial.Authority))
        {
            return url;
        }
        throw new InvalidOperationException("Invalid Identity callback origin.");
    }

    private static string WebOrigin(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.UserInfo.Length == 0 &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) &&
        uri.Fragment.Length == 0 && uri.Query.Length == 0
            ? value.TrimEnd('/')
            : throw new InvalidOperationException("Invalid mail link configuration.");
}
