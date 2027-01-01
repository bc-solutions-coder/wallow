using System.Text.Json;
using MimeKit;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

internal sealed class MailEvidence : IDisposable
{
    private sealed record Attempt(string Title, string Body, string Outcome);
    private readonly HashSet<string> _seen = [];
    private readonly HttpClient _client = new();

    public async Task ExpectAsync(int count, Guid id, string before, string after, CancellationToken ct, string outcome = "accepted")
    {
        string subject = $"Inquiry {id} Status Changed";
        await ExpectMessageAsync(count, subject, "Guest+Case@example.org", $"from {before} to {after}", ct, outcome, id);
    }

    public async Task ExpectMessageAsync(int count, string subject, string recipient, string content, CancellationToken ct,
        string outcome = "accepted", Guid? inquiryId = null)
    {
        JsonElement messages = await CountAsync(count, ct);
        Attempt[] ingress = await AttemptsAsync(ct);
        ingress.Should().HaveCount(count);
        ingress[^1].Title.Should().Be(subject);
        ingress[^1].Body.Should().Contain(content);
        ingress[^1].Outcome.Should().Be(outcome);
        JsonElement item = messages.EnumerateArray().Single(m => m.GetProperty("Subject").GetString() == subject &&
            !_seen.Contains(m.GetProperty("ID").GetString()!));
        string key = item.GetProperty("ID").GetString()!;
        _seen.Add(key);
        using Stream raw = await _client.GetStreamAsync($"https://probe/api/v1/message/{key}/raw", ct);
        using MimeMessage message = await MimeMessage.LoadAsync(raw, ct);
        message.Headers["Received"].Should().Contain($"for <{recipient}>;");
        message.Headers["Return-Path"].Should().Be("<notifications@example.org>");
        message.From.Mailboxes.Single().Address.Should().Be("notifications@example.org");
        message.To.Mailboxes.Single().Address.Should().Be(recipient);
        message.Cc.Count.Should().Be(0);
        message.Bcc.Count.Should().Be(0);
        message.HtmlBody.Should().Contain(content).And.NotContain("<script>").And.NotContain("Staff only");
        if (inquiryId is { } id)
        {
            message.HtmlBody.Should().Contain(id.ToString());
        }
    }

    private async Task<Attempt[]> AttemptsAsync(CancellationToken ct) =>
        await _client.GetFromJsonAsync<Attempt[]>("https://probe/attempts", ct) ?? [];

    public async Task VerifyOutageAsync(Guid id, CancellationToken ct)
    {
        Attempt[] attempts = await AttemptsAsync(ct);
        attempts.Select(a => a.Outcome).Should().Equal(
            Enumerable.Repeat("accepted", 7).Append("dropped").Append("unavailable"));
        attempts[^1].Title.Should().Contain(id.ToString());
        await CountAsync(8, ct);
    }

    public async Task RequireEmptyLoginSinkAsync(CancellationToken ct)
    {
        JsonElement login = await _client.GetFromJsonAsync<JsonElement>("http://mailpit:8025/api/v1/messages", ct);
        login.GetProperty("total").GetInt32().Should().Be(0, "the login SMTP sink must never receive a status email");
    }

    public async Task<JsonElement> CountAsync(int expected, CancellationToken ct)
    {
        await RequireEmptyLoginSinkAsync(ct);
        JsonElement inbox = await _client.GetFromJsonAsync<JsonElement>("https://probe/api/v1/messages", ct);
        inbox.GetProperty("total").GetInt32().Should().Be(expected);
        return inbox.GetProperty("messages");
    }

    public void Dispose() => _client.Dispose();
}
