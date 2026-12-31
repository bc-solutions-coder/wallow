namespace Wallow.Identity.Domain.Policies.ExternalLoginCallback;

internal static class ExternalSignInPolicy
{
    // Verifying a provider email permits linking. The local account independently determines MFA.
    public static bool RequiresChallenge(bool enrolled, bool exempt, bool enrollmentRequired, bool inGracePeriod) =>
        enrolled ? !exempt : enrollmentRequired && !inGracePeriod;
}
