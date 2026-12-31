using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MimeKit;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed partial class ManagedEmailJourneyTests
{
    private static async Task VerifySharedEmailAsync(CancellationToken ct)
    {
        await using ServiceProvider services = Services(new Clock(), sharedEnabled: true);
        TenantId tenant = TenantId.New();
        ManagedEmailOptions settings = services.GetRequiredService<IOptionsMonitor<ManagedEmailOptions>>().CurrentValue;
        settings.DispatchEnabled = true;
        const string sender = "reports@example.org";
        foreach (string profile in new[] { "default", sender })
        {
            EmailRoute route = Route(tenant);
            route.Purpose = "SharedEmail";
            route.Policy = EmailPolicy.Required;
            route.SenderProfile = profile;
            if (profile == sender)
            {
                route.ConfigurationKey = "wallowreports";
            }
            settings.Routes.Add(route);
        }

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(tenant);
        IEmailService service = scope.ServiceProvider.GetRequiredService<IEmailService>();
        using HttpClient sink = new() { BaseAddress = new Uri("http://apprise-mailpit:8025/api/v1/") };
        HashSet<string> known = await ReadIdsAsync(sink, ct);
        const string recipient = "Guest+Case@example.org";
        const string html = "<p>Résumé ☕ &amp; 顧客</p>";
        string title = $"Rapport {Guid.NewGuid():N}".PadRight(500, 'é');

        await service.SendAsync(recipient, null, title, html, ct);
        await VerifyReceiptAsync("notifications@example.org", null, null, null);

        byte[] pdf = [0, 1, 255, 13, 10, 42];
        const string filename = "Résumé été 2026.pdf";
        await service.SendWithAttachmentAsync(recipient, sender, title, html, pdf, filename, "application/pdf", ct);
        await VerifyReceiptAsync(sender, pdf, filename, "application/pdf");

        byte[] limit = new byte[10 * 1024 * 1024];
        for (int i = 0; i < limit.Length; i++)
        {
            limit[i] = (byte)(i % 251);
        }
        await service.SendWithAttachmentAsync(recipient, null, title, html, limit, "large.bin", cancellationToken: ct);
        await VerifyReceiptAsync("notifications@example.org", limit, "large.bin", "application/octet-stream");

        Func<Task> tooLarge = () => service.SendWithAttachmentAsync(recipient, null, title, html,
            new byte[limit.Length + 1], "too-large.bin", cancellationToken: ct);
        await tooLarge.Should().ThrowAsync<EmailSubmissionException>();
        Func<Task> unregistered = () => service.SendAsync(recipient, "unlisted@example.org", title, html, ct);
        await unregistered.Should().ThrowAsync<EmailSubmissionException>();
        (await ReadIdsAsync(sink, ct)).Should().BeEquivalentTo(known);

        async Task VerifyReceiptAsync(string expectedSender, byte[]? data, string? name, string? mime)
        {
            HashSet<string> current = await ReadIdsAsync(sink, ct);
            current.Should().HaveCount(known.Count + 1);
            string id = current.Except(known).Single();
            known = current;
            await using Stream raw = await sink.GetStreamAsync($"message/{id}/raw", ct);
            using MimeMessage mail = await MimeMessage.LoadAsync(raw, ct);
            mail.Headers["Received"].Should().Contain($"for <{recipient}>;");
            mail.Headers["Return-Path"].Should().Be($"<{expectedSender}>");
            mail.From.Mailboxes.Single().Address.Should().Be(expectedSender);
            mail.To.Mailboxes.Single().Address.Should().Be(recipient);
            mail.Cc.Count.Should().Be(0);
            mail.Bcc.Count.Should().Be(0);
            mail.Subject.Should().Be(title);
            mail.HtmlBody!.Trim().Should().Be(html);
            if (data is null)
            {
                mail.Attachments.Should().BeEmpty();
                return;
            }

            MimePart attachment = (MimePart)mail.Attachments.Single();
            attachment.FileName.Should().Be(name);
            attachment.ContentType.MimeType.Should().Be(mime);
            using MemoryStream bytes = new();
            await attachment.Content!.DecodeToAsync(bytes, ct);
            bytes.GetBuffer().AsSpan(0, (int)bytes.Length).SequenceEqual(data).Should().BeTrue();
        }
    }

    private static async Task<HashSet<string>> ReadIdsAsync(HttpClient sink, CancellationToken ct)
    {
        using JsonDocument page = JsonDocument.Parse(await sink.GetStringAsync("messages?limit=100", ct));
        HashSet<string> ids = page.RootElement.GetProperty("messages").EnumerateArray()
            .Select(summary => summary.GetProperty("ID").GetString()!).ToHashSet();
        ids.Should().HaveCount(page.RootElement.GetProperty("total").GetInt32());
        return ids;
    }
}
