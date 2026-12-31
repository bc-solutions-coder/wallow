using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Configuration;

namespace Wallow.Identity.Domain.Policies.OrganizationClientsRegister;

internal sealed record ClientRegistrationNames(string Name, string? DisplayName, string? Tagline, bool Reserved)
{
    public bool MissingName => Name.Length == 0;
    public bool LongName => Name.Length > 200;
    public bool LongDisplayName => DisplayName is { Length: > 200 };
    public bool LongTagline => Tagline is { Length: > 500 };

    public static ClientRegistrationNames Evaluate(RegisteredClientKind? kind, string? name,
        string? displayName, string? tagline, ForkBrandingOptions platform)
    {
        string clientName = name?.Trim() ?? string.Empty;
        if (kind != RegisteredClientKind.Application)
        {
            return new(clientName, null, null, false);
        }

        string? display = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        string effective = display ?? clientName;
        return new(clientName, display, string.IsNullOrWhiteSpace(tagline) ? null : tagline.Trim(),
            effective.Length > 0 && platform.IsReservedDisplayName(effective));
    }
}
