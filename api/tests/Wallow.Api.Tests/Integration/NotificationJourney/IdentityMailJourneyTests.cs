using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Wallow.Identity.Domain.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

[Trait("Category", "E2E")]
[Trait("Fixture", "IdentityMailJourney")]
public sealed partial class IdentityMailJourneyTests
{
    private const string Auth = "/v1/identity/auth/";
    public static bool IsFixture => Environment.GetEnvironmentVariable("WALLOW_NOTIFICATION_JOURNEY") == "1" &&
        File.Exists("/fixture/identity");

    [Fact(Skip = "Requires scripts/test-notification-journey.sh --identity", SkipUnless = nameof(IsFixture))]
    public async Task MailboxOwner_CanVerifyResetAndSignIn_WithoutATenant()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        // Complete the application's first-run gate. None of the anonymous requests
        // carries this administrator's identity, tenant, permissions or cookie.
        WallowUser admin = WallowUser.Create("Setup", "Admin", "setup@example.org", TimeProvider.System);
        Organization owner = Organization.Create(default, "Setup", "journey-setup", admin.Id, TimeProvider.System);
        Organization other = Organization.Create(default, "Other", "journey-other", admin.Id, TimeProvider.System);
        TenantId unrelated = owner.TenantId;
        await using JourneyHost host = new(unrelated, identity: true);
        host.UseKestrel(0);
        await host.SeedAsync(owner, other, admin, ct);
        // Kestrel's underlying handler can follow redirects before the factory's
        // redirect middleware sees the cookie. Stop at the local API boundary.
        using HttpClient origin = host.CreateClient();
        using SocketsHttpHandler transport = new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false
        };
        using HttpClient client = new(transport, disposeHandler: false) { BaseAddress = origin.BaseAddress };
        using SocketsHttpHandler probe = new() { UseProxy = false, AllowAutoRedirect = false };
        using HttpClient sink = new(probe, disposeHandler: false)
        {
            BaseAddress = new Uri("https://probe/api/v1/")
        };
        string email = $"login-{Guid.NewGuid():N}@example.org";
        string password = $"Welcome!{Guid.NewGuid():N}4";
        await PostAsync("register", new { email, password, confirmPassword = password });
        string verifyToken = await TokenAsync("Verify your email address", "token");
        string verify = $"{Auth}verify-email?email={Uri.EscapeDataString(email)}&token={verifyToken}";
        using HttpResponseMessage confirmed = await client.GetAsync(verify, ct);
        confirmed.StatusCode.Should().Be(HttpStatusCode.OK);
        using HttpResponseMessage repeated = await client.GetAsync(verify, ct);
        repeated.IsSuccessStatusCode.Should().BeFalse();
        await ReadAsync("Welcome to Wallow");

        await PostAsync("forgot-password", new { email });
        string reset = await TokenAsync("Password Reset Request", "token");
        await PostAsync("reset-password", new { email, token = Uri.UnescapeDataString(reset), newPassword = $"Changed!{Guid.NewGuid():N}2" });
        await ReadAsync("Your Password Has Been Changed");

        await PostAsync("passwordless/magic-link", new { email });
        string magic = await TokenAsync("Your Magic Link", "magicLinkToken");
        string callback = $"{Auth}passwordless/magic-link/verify?token={magic}";
        using HttpResponseMessage magicLogin = await client.GetAsync(callback, ct);
        await ExchangeAsync(magicLogin);
        using HttpResponseMessage replay = await client.GetAsync(callback, ct);
        replay.IsSuccessStatusCode.Should().BeFalse();

        await PostAsync("passwordless/otp", new { email });
        string code = Otp().Match(await ReadAsync("Your Login Code")).Groups[1].Value;
        code.Length.Should().Be(6);
        using HttpResponseMessage otpLogin = await client.PostAsJsonAsync(Auth + "passwordless/otp/verify", new { email, code }, ct);
        await ExchangeAsync(otpLogin);

        using IServiceScope scope = host.Services.CreateScope();
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        (await db.PlatformEmails.CountAsync(m => m.Status == EmailStatus.Accepted, ct)).Should().Be(6);
        (await db.EmailMessages.IgnoreQueryFilters().CountAsync(ct)).Should().Be(0);
        await TenantMailJourney.VerifyAsync(host, unrelated, sink, ct);
        using JsonDocument delivered = JsonDocument.Parse(await sink.GetStringAsync("messages", ct));
        delivered.RootElement.GetProperty("total").GetInt32().Should().Be(15);
        using JsonDocument login = JsonDocument.Parse(await sink.GetStringAsync("http://mailpit:8025/api/v1/messages", ct));
        login.RootElement.GetProperty("total").GetInt32().Should().Be(0);
        await File.WriteAllTextAsync("/fixture/verified", "ok", ct);

        async Task PostAsync(string route, object request)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync(Auth + route, request, ct);
            response.IsSuccessStatusCode.Should().BeTrue($"{route} should succeed (HTTP {(int)response.StatusCode})");
        }

        async Task ExchangeAsync(HttpResponseMessage response)
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            string ticket = body.RootElement.GetProperty("signInTicket").GetString()!;
            string path = $"{Auth}exchange-ticket?ticket={Uri.EscapeDataString(ticket)}";
            using HttpResponseMessage exchange = await client.GetAsync(path, ct);
            exchange.StatusCode.Should().Be(HttpStatusCode.Redirect);
            exchange.Headers.Location!.Host.Should().Be("auth.example.org");
            exchange.Headers.Contains("Set-Cookie").Should().BeTrue();
            using HttpResponseMessage used = await client.GetAsync(path, ct);
            used.IsSuccessStatusCode.Should().BeFalse();
            used.Headers.Contains("Set-Cookie").Should().BeFalse();
        }

        async Task<string> TokenAsync(string subject, string parameter)
        {
            string html = WebUtility.HtmlDecode(await ReadAsync(subject));
            string href = Link().Match(html).Groups[1].Value;
            Uri.TryCreate(href, UriKind.Absolute, out Uri? uri).Should().BeTrue();
            uri!.Host.Should().Be("auth.example.org");
            string token = QueryHelpers.ParseQuery(uri.Query)[parameter].ToString();
            string.IsNullOrEmpty(token).Should().BeFalse();
            return Uri.EscapeDataString(token);
        }

        async Task<string> ReadAsync(string subject)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(80);
            while (DateTime.UtcNow < deadline)
            {
                using JsonDocument data = JsonDocument.Parse(await sink.GetStringAsync("messages", ct));
                JsonElement item = data.RootElement.GetProperty("messages").EnumerateArray()
                    .SingleOrDefault(m => m.GetProperty("Subject").GetString() == subject);
                if (item.ValueKind == JsonValueKind.Object)
                {
                    string id = item.GetProperty("ID").GetString()!;
                    using Stream raw = await sink.GetStreamAsync($"message/{id}/raw", ct);
                    using MimeMessage mail = await MimeMessage.LoadAsync(raw, ct);
                    mail.From.Mailboxes.Single().Address.Should().Be("notifications@example.org");
                    mail.To.Mailboxes.Single().Address.Should().Be(email);
                    return mail.HtmlBody!;
                }
                await Task.Delay(250, ct);
            }
            throw new TimeoutException($"Missing Identity receipt for {subject}.");
        }
    }

    [GeneratedRegex("href=\"(https://auth[.]example[.]org/[^\"]+)\"", RegexOptions.None, 1000)]
    private static partial Regex Link();

    [GeneratedRegex(@">([0-9]{6})<", RegexOptions.None, 1000)]
    private static partial Regex Otp();
}
