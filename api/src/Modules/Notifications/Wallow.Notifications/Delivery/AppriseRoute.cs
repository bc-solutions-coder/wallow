using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;

namespace Wallow.Notifications.Infrastructure.Delivery;

public abstract partial class AppriseRoute
{
    public Guid TenantId { get; set; }
    public bool Enabled { get; set; }
    public string Revision { get; set; } = "";
    public string Origin { get; set; } = "";
    public string ConfigurationKey { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public bool RejectsBeforeSendOn429 { get; set; }

    internal bool IsValidEndpoint(IHostEnvironment environment)
    {
        if (ConfigurationKey is null || Tag is null || Username is null || Revision is null)
        {
            return false;
        }
        bool isolated = environment.IsEnvironment("Testing") && Origin == "http://apprise:8000";
        return (isolated || (Uri.TryCreate(Origin, UriKind.Absolute, out Uri? uri) &&
                uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
                Origin == uri.GetLeftPart(UriPartial.Authority)))
            && Token().IsMatch(ConfigurationKey) && Token().IsMatch(Tag)
            && !Tag.Equals("all", StringComparison.OrdinalIgnoreCase)
            && Name().IsMatch(Username) && !string.IsNullOrWhiteSpace(Password)
            && Name().IsMatch(Revision);
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z")]
    private static partial Regex Token();
}
