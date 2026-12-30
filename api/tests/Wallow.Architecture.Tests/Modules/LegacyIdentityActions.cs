namespace Wallow.Architecture.Tests.Modules;

// This list only shrinks. Delete it once the last ordinary Identity action moves.
internal static class LegacyIdentityActions
{
    internal static HashSet<string> Remaining { get; } = new(StringComparer.Ordinal)
    {
        "AuthorizeContextController.Get",
    };
}
