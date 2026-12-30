namespace Wallow.Architecture.Tests.Modules;

// This list only shrinks. Delete it once the last ordinary Identity action moves.
internal static class LegacyIdentityActions
{
    internal static HashSet<string> Remaining { get; } = new(StringComparer.Ordinal)
    {
        "AccountController.ChangeEmail",
        "AccountController.CompleteExternalRegistration",
        "AccountController.ConfirmEmailChange",
        "AccountController.ExchangeTicket",
        "AccountController.ExternalLogin",
        "AccountController.ExternalLoginCallback",
        "AccountController.ForgotPassword",
        "AccountController.GetClientTenant",
        "AccountController.GetExternalProviders",
        "AccountController.Login",
        "AccountController.Register",
        "AccountController.ResetPassword",
        "AccountController.SendMagicLink",
        "AccountController.SendOtp",
        "AccountController.SignOut",
        "AccountController.ValidateRedirectUri",
        "AccountController.VerifyEmail",
        "AccountController.VerifyMagicLink",
        "AccountController.VerifyMfaChallenge",
        "AccountController.VerifyOtp",
        "ApiKeysController.CreateApiKey",
        "ApiKeysController.ListApiKeys",
        "ApiKeysController.RevokeApiKey",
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
