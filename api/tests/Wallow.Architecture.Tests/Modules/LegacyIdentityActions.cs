namespace Wallow.Architecture.Tests.Modules;

// This list only shrinks. Delete it once the last ordinary Identity action moves.
internal static class LegacyIdentityActions
{
    internal static HashSet<string> Remaining { get; } = new(StringComparer.Ordinal)
    {
        "AccountController.CompleteExternalRegistration",
        "AccountController.ExchangeTicket",
        "AccountController.ExternalLogin",
        "AccountController.ExternalLoginCallback",
        "AccountController.GetClientTenant",
        "AccountController.GetExternalProviders",
        "AccountController.Login",
        "AccountController.SignOut",
        "AccountController.ValidateRedirectUri",
        "AccountController.VerifyMfaChallenge",
        "AuthorizeContextController.Get",
        "MeAuthorizationsController.ListConnectedApplications",
        "MeAuthorizationsController.WithdrawConsent",
        "MfaController.AdminClearLockout",
        "MfaController.AdminDisableMfa",
        "MfaController.ConfirmEnrollment",
        "MfaController.Disable",
        "MfaController.EnrollTotp",
        "MfaController.ExchangeEnrollmentToken",
        "MfaController.GetStatus",
        "MfaController.IssueEnrollmentToken",
        "MfaController.RegenerateBackupCodes",
        "SessionController.ListSessions",
        "SessionController.RevokeSession",
    };
}
