using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Application.Queries.IsSetupRequired;
using Wallow.Inquiries.Application.Commands.AddInquiryComment;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;
using Wallow.Inquiries.Application.Queries.GetInquiries;
using Wallow.Inquiries.Application.Queries.GetInquiryById;
using Wallow.Inquiries.Application.Queries.GetInquiryComments;
using Wallow.Inquiries.Application.Queries.GetInquirySummaries;
using Wallow.Inquiries.Application.Queries.GetSubmittedInquiries;
using Wallow.Inquiries.Application.Queries.GetSubmittedInquirySummaries;
using Wallow.Notifications.Application.Channels.Email.Commands.UpdateEmailPreferences;
using Wallow.Notifications.Application.Channels.Email.Queries.GetEmailPreferences;
using Wallow.Notifications.Application.Channels.InApp.Commands.ArchiveNotification;
using Wallow.Notifications.Application.Channels.InApp.Commands.MarkAllNotificationsRead;
using Wallow.Notifications.Application.Channels.InApp.Commands.MarkNotificationRead;
using Wallow.Notifications.Application.Channels.InApp.Queries.GetUnreadCount;
using Wallow.Notifications.Application.Channels.InApp.Queries.GetUserNotifications;
using Wallow.Notifications.Application.Channels.Preferences.Commands.SetChannelEnabled;
using Wallow.Notifications.Application.Channels.Preferences.Queries.GetUserNotificationSettings;
using Wallow.Notifications.Application.Channels.Push.Commands.DeliverPush;
using Wallow.Notifications.Application.Channels.Push.Commands.DeregisterDevice;
using Wallow.Notifications.Application.Channels.Push.Commands.RegisterDevice;
using Wallow.Notifications.Application.Channels.Push.Commands.RemoveTenantPushConfig;
using Wallow.Notifications.Application.Channels.Push.Commands.SendPush;
using Wallow.Notifications.Application.Channels.Push.Commands.SetTenantPushEnabled;
using Wallow.Notifications.Application.Channels.Push.Commands.UpsertTenantPushConfig;
using Wallow.Notifications.Application.Channels.Push.Queries.GetTenantPushConfig;
using Wallow.Notifications.Application.Channels.Push.Queries.GetUserDevices;
using Wallow.Notifications.Application.Preferences.Commands;
using Wallow.Notifications.Application.Preferences.Queries;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Branding.Events;
using Wallow.Shared.Contracts.Delivery.Events;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Notifications.Events;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Settings;
using Wallow.Storage.Application.Commands.CompletePresignedUpload;
using Wallow.Storage.Application.Commands.CreateBucket;
using Wallow.Storage.Application.Commands.DeleteBucket;
using Wallow.Storage.Application.Commands.DeleteFile;
using Wallow.Storage.Application.Queries.GetBucketByName;
using Wallow.Storage.Application.Queries.GetFileById;
using Wallow.Storage.Application.Queries.GetFilesByBucket;
using Wallow.Storage.Application.Queries.GetPresignedUrl;
using Wallow.Storage.Application.Queries.GetUploadPresignedUrl;

namespace Wallow.Api.Messaging;

/// <summary>
/// Classify by the concrete message, never by a property name or an untrusted header.
/// Account-only notices and control-plane work cannot acquire business authority.
/// </summary>
internal readonly record struct DeliveryContract(DeliveryKind Kind, Guid? TenantId = null, TenantLifecycle? State = null)
{
    private static DeliveryContract Management => new(DeliveryKind.Management);
    private static DeliveryContract Business(Guid? id, TenantLifecycle? state = null) => new(DeliveryKind.Business, id, state);
    private static DeliveryContract Optional(Guid? id) => id is null ? Management : Business(id);
    private static DeliveryContract Inline(Guid? id = null) => new(DeliveryKind.Inline, id);

    public static DeliveryContract For(object message) => message switch
    {
        AccessRequestedEvent e => Business(e.TenantId),
        ClientBrandingUpdatedEvent e => Business(e.OrganizationId),
        ClientDeletedEvent e => Business(e.OrganizationId),
        ClientRegisteredEvent e => Business(e.OrganizationId),
        ClientReinstatedByPlatformEvent e => Business(e.OrganizationId),
        ClientReinstatedEvent e => Business(e.OrganizationId),
        ClientSecretRotatedEvent e => Business(e.OrganizationId),
        ClientSuspendedByPlatformEvent e => Business(e.OrganizationId),
        ClientSuspendedEvent e => Business(e.OrganizationId),
        DeleteBucketCommand e => Inline(e.TenantId),
        DeliverPushCommand e => Business(e.TenantId),
        EmailSentEvent e => Business(e.TenantId),
        EmailVerificationRequestedEvent e => Optional(e.TenantId),
        EmailVerifiedEvent e => Optional(e.TenantId),
        GetTenantPushConfigQuery e => Inline(e.TenantId),
        GetUploadPresignedUrlQuery e => Inline(e.TenantId),
        InquiryCommentAddedEvent e => Business(e.TenantId),
        InquiryStatusChangedEvent => Business(null),
        InquirySubmittedEvent => Business(null),
        InvitationCreatedEvent e => Business(e.TenantId),
        MagicLinkRequestedEvent e => Optional(e.TenantId),
        MembershipTransitionedEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId)),
        NotificationCreatedEvent e => Business(e.TenantId),
        OrganizationArchivedEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId), TenantLifecycle.Archived),
        OrganizationCreatedEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId)),
        OrganizationDeletedEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId), TenantLifecycle.Deleted),
        OrganizationMemberAddedEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId)),
        OrganizationMemberRemovedEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId)),
        OrganizationReactivatedEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId)),
        OrganizationReinstatedByPlatformEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId)),
        OrganizationSettingsUpdatedEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId)),
        OrganizationSuspendedByPlatformEvent e => Business(DeliveryOwner.Agree(e.TenantId, e.OrganizationId), TenantLifecycle.Suspended),
        OtpCodeRequestedEvent e => Optional(e.TenantId),
        PasswordChangedEvent e => Optional(e.TenantId),
        PasswordResetRequestedEvent e => Optional(e.TenantId),
        PushSentEvent e => Business(e.TenantId),
        RegisterDeviceCommand e => Inline(e.TenantId.Value),
        RemoveTenantPushConfigCommand e => Inline(e.TenantId.Value),
        SendPushCommand e => Inline(e.TenantId.Value),
        SetTenantPushEnabledCommand e => Inline(e.TenantId.Value),
        SmsSentEvent e => Business(e.TenantId),
        TelemetryDesiredChangedEvent => Management,
        TenantSettingChangedEvent e => new(DeliveryKind.Settings, e.TenantId.Value),
        UserSettingChangedEvent e => new(DeliveryKind.Settings, e.TenantId.Value),
        UpsertTenantPushConfigCommand e => Inline(e.TenantId.Value),
        UserAccountLockedOutEvent e => Optional(e.TenantId),
        UserEmailChangeRequestedEvent e => Optional(e.TenantId),
        UserEmailChangedEvent e => Optional(e.TenantId),
        UserLoginFailedEvent e => Optional(e.TenantId),
        UserLoginSucceededEvent e => Optional(e.TenantId),
        UserMfaBackupCodesRegeneratedEvent e => Optional(e.TenantId),
        UserMfaDisabledEvent e => Optional(e.TenantId),
        UserMfaEnabledEvent e => Optional(e.TenantId),
        UserMfaLockedOutEvent e => Optional(e.TenantId),
        UserMfaLockoutClearedEvent e => Optional(e.TenantId),
        UserRegisteredEvent e => Optional(e.TenantId),
        UserRoleChangedEvent e => Business(e.TenantId),
        UserSessionEvictedEvent e => Business(e.TenantId),
        BootstrapAdminCommand or IsSetupRequiredQuery => new(DeliveryKind.Setup),
        AddInquiryCommentCommand or
        ArchiveNotificationCommand or
        CompletePresignedUploadCommand or
        CreateBucketCommand or
        DeleteFileCommand or
        DeregisterDeviceCommand or
        GetBucketByNameQuery or
        GetChannelPreferencesQuery or
        GetEmailPreferencesQuery or
        GetFileByIdQuery or
        GetFilesByBucketQuery or
        GetInquiriesQuery or
        GetInquiryByIdQuery or
        GetInquiryCommentsQuery or
        GetInquirySummariesQuery or
        GetPresignedUrlQuery or
        GetSubmittedInquiriesQuery or
        GetSubmittedInquirySummariesQuery or
        GetUnreadCountQuery or
        GetUserDevicesQuery or
        GetUserNotificationSettingsQuery or
        GetUserNotificationsQuery or
        MarkAllNotificationsReadCommand or
        MarkNotificationReadCommand or
        SetChannelEnabledCommand or
        SetChannelPreferenceCommand or
        SubmitInquiryCommand or
        UpdateEmailPreferencesCommand or
        UpdateInquiryStatusCommand => Inline(),
        IIntegrationEvent => throw new UnauthorizedAccessException("Unclassified integration event."),
        _ => new(DeliveryKind.Other)
    };
}

internal enum DeliveryKind
{
    Other,
    Setup,
    Settings,
    Management,
    Inline,
    Business
}
