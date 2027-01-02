namespace Wallow.Shared.Kernel.Identity.Authorization;

public static class ScopePermissionMapper
{
    public static string? MapScopeToPermission(string scope)
    {
        return scope switch
        {
            // Identity - Users
            "users.read" => PermissionType.UsersRead,
            "users.write" => PermissionType.UsersUpdate,
            "users.manage" => PermissionType.UsersDelete,

            // Identity - Roles
            "roles.read" => PermissionType.RolesRead,
            "roles.write" => PermissionType.RolesUpdate,
            "roles.manage" => PermissionType.RolesDelete,

            // No OAuth scope grants OrganizationsDelete; deletion requires user authorization
            // and confirmation of the organization name.
            "organizations.read" => PermissionType.OrganizationsRead,
            "organizations.write" => PermissionType.OrganizationsUpdate,
            "organizations.manage" => PermissionType.OrganizationsManageMembers,

            // API Keys
            "apikeys.read" => PermissionType.ApiKeysRead,
            "apikeys.write" => PermissionType.ApiKeysUpdate,
            "apikeys.manage" => PermissionType.ApiKeyManage,

            // Storage
            "storage.read" => PermissionType.StorageRead,
            "storage.write" => PermissionType.StorageWrite,

            "notifications.read" => PermissionType.NotificationRead,
            "notifications.write" => PermissionType.NotificationsWrite,
            "notifications.preferences" => PermissionType.EmailPreferenceManage,
            "push.read" => PermissionType.PushRead,
            "push.manage" => PermissionType.PushConfigWrite,

            // Configuration
            "configuration.read" => PermissionType.ConfigurationRead,
            "configuration.manage" => PermissionType.ConfigurationManage,

            // Inquiries
            "inquiries.own" => PermissionType.InquiriesOwn,
            "inquiries.read" => PermissionType.InquiriesRead,
            "inquiries.write" => PermissionType.InquiriesWrite,

            // Platform
            "webhooks.manage" => PermissionType.WebhooksManage,

            _ => null // Unknown scopes are ignored
        };
    }
}
