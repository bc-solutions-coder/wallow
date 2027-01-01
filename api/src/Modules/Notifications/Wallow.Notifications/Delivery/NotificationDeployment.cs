using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Delivery;

/// <summary>Validate the same immutable inputs during offline preflight and before registering any worker.</summary>
public static class NotificationDeployment
{
    private sealed record Routes(ManagedEmailOptions? ManagedEmail, ManagedSmsOptions? ManagedSms, ManagedPushOptions? ManagedPush);

    private static readonly JsonSerializerOptions _json = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter(null, allowIntegerValues: false) }
    };

    public static bool CanSendDirect(IConfiguration configuration) =>
        configuration["Notifications:Mode"] is null or "direct" or "mixed" &&
        !configuration.GetValue<bool>("Notifications:SendPaused") &&
        !configuration.GetValue<bool>("Notifications:RecoveryRequired");

    // Preserve resolution of historical jobs. No production mode can safely infer
    // that a failed legacy SMTP call was never accepted.
    public static bool CanRetryLegacy(IConfiguration configuration) =>
        configuration["Notifications:Mode"] is null && CanSendDirect(configuration);

    public static bool Configure(ConfigurationManager configuration, IHostEnvironment environment)
    {
        try
        {
            IConfigurationSection section = configuration.GetSection("Notifications");
            string? mode = section["Mode"];
            string? file = section["ConfigFile"];
            bool paused = section.GetValue<bool>("SendPaused") || section.GetValue<bool>("RecoveryRequired");
            if (mode is null && file is null && (environment.IsDevelopment() || environment.IsEnvironment("Testing")))
            {
                if (paused)
                {
                    Pause(configuration);
                }
                return true;
            }

            if (mode is null)
            {
                section["Mode"] = mode = "disabled";
            }
            if (mode is not ("disabled" or "direct" or "mixed" or "managed") ||
                section.GetChildren().Any(s => s.Key.StartsWith("Managed", StringComparison.OrdinalIgnoreCase)) ||
                !string.Equals(section["Email:Provider"] ?? "Smtp", "Smtp", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            SmtpSettings smtp = configuration.GetSection("Smtp").Get<SmtpSettings>() ?? new();
            if (mode is "direct" or "mixed" && (!smtp.UseSsl || smtp.Port is < 1 or > 65535 ||
                Uri.CheckHostName(smtp.Host) == UriHostNameType.Unknown || string.IsNullOrWhiteSpace(smtp.Username) ||
                string.IsNullOrWhiteSpace(smtp.Password) || smtp.Password == "CHANGE_ME" || string.IsNullOrWhiteSpace(smtp.DefaultFromName) ||
                !AppriseEmailAdapter.IsMailbox(smtp.DefaultFromAddress)))
            {
                return false;
            }
            if (mode is "disabled" or "direct")
            {
                return string.IsNullOrEmpty(file);
            }
            if (file is null || !Path.IsPathFullyQualified(file) || new FileInfo(file).Length is <= 0 or > 1048576)
            {
                return false;
            }

            using FileStream stream = File.OpenRead(file);
            Routes? routes = JsonSerializer.Deserialize<Routes>(stream, _json);
            if (routes is null || !Valid(routes, mode, environment, smtp.Password, section["GatewayOrigin"]))
            {
                return false;
            }

            // Bind the validated snapshot. Never reload secrets independently of the selected mode.
            using MemoryStream snapshot = new(JsonSerializer.SerializeToUtf8Bytes(new { Notifications = routes }, _json));
            using ConfigurationManager source = new();
            source.AddJsonStream(snapshot);
            configuration.AddInMemoryCollection(source.AsEnumerable().Where(pair => pair.Value is not null));
            if (paused)
            {
                Pause(configuration);
            }
            return true;
        }
        catch (Exception)
        {
            // Binder, filesystem and JSON diagnostics may contain secret values or filenames.
            return false;
        }
    }

    private static void Pause(ConfigurationManager configuration)
    {
        configuration["Notifications:ManagedEmail:DispatchEnabled"] = "false";
        configuration["Notifications:ManagedSms:DispatchEnabled"] = "false";
        configuration["Notifications:ManagedPush:DispatchEnabled"] = "false";
    }

    private static bool Valid(Routes routes, string mode, IHostEnvironment environment, string? smtpPassword, string? approvedOrigin)
    {
        ManagedEmailOptions email = routes.ManagedEmail ?? new();
        ManagedSmsOptions sms = routes.ManagedSms ?? new();
        ManagedPushOptions push = routes.ManagedPush ?? new();
        bool complete = email.EnqueueEnabled && email.IdentityEnabled && email.SharedEnabled;
        if (complete != (mode == "managed") ||
            !(email.EnqueueEnabled || email.IdentityEnabled || email.SharedEnabled || sms.EnqueueEnabled || push.EnqueueEnabled) ||
            email.SharedEnabled && !email.Routes.Any(r => r.Purpose == "SharedEmail" && r.SenderProfile == "default") ||
            email.EnqueueEnabled && !email.Routes.Any(r => r.SenderProfile == "inquiries") ||
            email.IdentityEnabled && !email.EnqueueEnabled ||
            email.IdentityEnabled && !_platformPurposes.All(p => email.PlatformRoutes.Any(r => r.Purpose == p)) ||
            sms.EnqueueEnabled && sms.Routes.Count == 0 ||
            // Web Push only needs the tenant VAPID key. A missing native profile always blocks native dispatch.
            push.AdditionalSelfTestTypes.Any(t => !push.Allows(t)))
        {
            return false;
        }

        HashSet<string> secrets = new(StringComparer.Ordinal);
        HashSet<(string Origin, string Username)> users = [];
        Dictionary<(string Origin, string Key), AppriseRoute> keys = [];
        foreach (AppriseRoute route in email.Routes.Concat(email.PlatformRoutes).Concat(email.RetiringRoutes)
            .Cast<AppriseRoute>().Concat(sms.Routes).Concat(push.Routes))
        {
            if (route.Origin != approvedOrigin || !route.IsValidEndpoint(environment) || !route.Origin.StartsWith("https://", StringComparison.Ordinal) ||
                route.Password == smtpPassword || route.Password.Length is < 32 or > 255 ||
                !route.Password.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                return false;
            }
            // Multiple purposes in the same tenant may map to one fixed sender.
            if (keys.TryGetValue((route.Origin, route.ConfigurationKey), out AppriseRoute? other))
            {
                if (route is not EmailRoute current || other is not EmailRoute prior ||
                    current.TenantId != prior.TenantId || current.SenderProfile != prior.SenderProfile ||
                    current.Username != prior.Username || current.Password != prior.Password || current.Revision != prior.Revision)
                {
                    return false;
                }
            }
            else
            {
                if (!secrets.Add(route.Password) || !users.Add((route.Origin, route.Username)))
                {
                    return false;
                }
                keys.Add((route.Origin, route.ConfigurationKey), route);
            }
        }

        return email.Routes.Concat(email.PlatformRoutes).Concat(email.RetiringRoutes).All(r =>
                r.Tag == "email" && EmailRoutes.IsValid(r, environment) && ValidPurpose(r)) &&
            email.Routes.All(r => r.TenantId != Guid.Empty) && email.PlatformRoutes.All(r => r.TenantId == Guid.Empty) &&
            email.Routes.Concat(email.PlatformRoutes).GroupBy(r =>
                (r.TenantId, r.Purpose, r.SenderProfile, r.Policy, r.NotificationType)).All(g => g.Count() == 1) &&
            email.Routes.Concat(email.PlatformRoutes).Concat(email.RetiringRoutes)
                .GroupBy(r => r.Fingerprint()).All(g => g.Count() == 1) &&
            sms.Routes.All(r => r.TenantId != Guid.Empty && r.TenantId != TenantId.Platform.Value && AppriseSmsAdapter.Valid(r)) &&
            sms.Routes.GroupBy(r => r.TenantId).All(g => g.Count() == 1) &&
            push.Routes.All(ApprisePushAdapter.IsValidProfile) &&
            push.Routes.GroupBy(r => (r.TenantId, r.Platform, r.Profile, r.Revision)).All(g => g.Count() == 1);
    }

    private static readonly string[] _platformPurposes =
    [
        "MagicLinkRequested", "OtpCodeRequested",
        "EmailVerificationRequested", "PasswordResetRequested", "EmailVerified", "PasswordChanged"
    ];

    private static bool ValidPurpose(EmailRoute route)
    {
        if (_platformPurposes.Contains(route.Purpose))
        {
            return route.TenantId == Guid.Empty && route.SenderProfile == IdentityMail.Sender && route.Policy == EmailPolicy.Required;
        }
        if (route.TenantId == Guid.Empty || route.TenantId == TenantId.Platform.Value)
        {
            return false;
        }
        return route.Purpose switch
        {
            "SharedEmail" => route.Policy == EmailPolicy.Required,
            "InquirySubmitted" => route.SenderProfile == "inquiries" && route.Policy == EmailPolicy.Required,
            "InquiryCommentAdded" or "InquiryStatusChanged" => route.SenderProfile == "inquiries" &&
                (route.Policy == EmailPolicy.Guest || route.NotificationType ==
                    (route.Purpose == "InquiryCommentAdded" ? "InquiryComment" : route.Purpose)),
            "OrganizationCreated" or "OrganizationMemberAdded" => route.SenderProfile == IdentityMail.Sender &&
                route.NotificationType == route.Purpose,
            _ => IdentityMail.Owns(route.Purpose) && route.SenderProfile == IdentityMail.Sender && route.Policy == EmailPolicy.Required
        };
    }
}
