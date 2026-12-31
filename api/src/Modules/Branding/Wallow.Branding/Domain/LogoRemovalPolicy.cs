namespace Wallow.Branding.Domain;

/// <summary>Each staged key is unique. A committed key is never reused after displacement.</summary>
public static class LogoRemovalPolicy
{
    // A successful transaction identifies its actual predecessor under the client lock.
    public static string? AfterCommit(string? displaced, string? current) =>
        displaced == current ? null : displaced;

    // A confirmed null is different from an unavailable primary.
    public static IEnumerable<string> AfterFailure(string? previous, string? candidate, bool confirmed, string? current)
    {
        if (!confirmed)
        {
            yield break;
        }

        if (candidate is not null && candidate != current)
        {
            yield return candidate;
        }

        if (previous is not null && previous != candidate && previous != current)
        {
            yield return previous;
        }
    }
}
