namespace Wallow.Identity.Domain.Policies.ExternalLoginCallback;

internal enum ExternalSignInStep
{
    SignIn,
    Challenge,
    Enroll
}

internal static class ExternalSignInPolicy
{
    // Verifying a provider email permits linking. The local account independently determines MFA.
    public static ExternalSignInStep Decide(bool enrolled, bool exempt, bool enrollmentRequired, bool inGracePeriod)
    {
        if (enrolled)
        {
            return exempt ? ExternalSignInStep.SignIn : ExternalSignInStep.Challenge;
        }

        return enrollmentRequired && !inGracePeriod ? ExternalSignInStep.Enroll : ExternalSignInStep.SignIn;
    }
}
