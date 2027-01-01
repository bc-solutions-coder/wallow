using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Notifications.Application.Channels.InApp.Commands.ArchiveNotification;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.InApp.Entities;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

public sealed partial class NotificationJourneyTests
{
    private static async Task VerifySubmissionAndRepliesAsync(
        JourneyHost host, TenantId tenant, InquiriesDbContext db, NotificationsDbContext mail,
        HttpClient staff, StatusObservers streams, MailEvidence sink, CancellationToken ct)
    {
        Guid user = Guid.NewGuid();
        using HttpClient owner = host.As(tenant, "inquiries.write notifications.read", user);
        using HttpClient restricted = host.As(tenant, "inquiries.write", user);
        SubmitInquiryRequest request = new("Guest", "Guest+Case@example.org", "555-0100", null, "Web",
            "Flexible", "April", "Question <script>alert()</script>");
        using HttpResponseMessage response = await owner.PostAsJsonAsync("/v1/inquiries", request, ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        JsonElement row = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        InquiryId id = InquiryId.Create(row.GetProperty("id").GetGuid());
        await streams.ExpectInquiryAsync(id.Value, "InquirySubmitted", ct);
        InquiryNotice submission = await db.Notices.SingleAsync(n => n.InquiryId == id && n.CommentId == null, ct);
        await ExpectDeliveryAsync(mail, submission.Id, EmailStatus.Accepted, ct, "InquirySubmitted");
        await sink.ExpectMessageAsync(5, "New Inquiry", "Team+Case@example.org", "Question &lt;script&gt;", ct);

        using StreamReader inbox = new(await owner.GetStreamAsync("/events?subscribe=Notifications", ct));
        using StreamReader denied = new(await restricted.GetStreamAsync("/events?subscribe=Notifications", ct));
        string path = $"/v1/inquiries/{id.Value}/comments";
        using HttpResponseMessage note = await staff.PostAsJsonAsync(path, new AddInquiryCommentRequest("Staff only", true), ct);
        note.StatusCode.Should().Be(HttpStatusCode.Created);
        await streams.ExpectInquiryAsync(id.Value, "InquiryCommentAdded", ct);
        InquiryNotice internalNote = await db.Notices.SingleAsync(n => n.InquiryId == id && n.CommentId != null, ct);

        using HttpResponseMessage reply = await staff.PostAsJsonAsync(path, new AddInquiryCommentRequest("Reply <script>", false), ct);
        reply.StatusCode.Should().Be(HttpStatusCode.Created);
        JsonElement preview = await StatusObservers.NextAsync(inbox, ct);
        preview.GetProperty("Type").GetString().Should().Be("NotificationCreated");
        preview.GetProperty("Payload").GetProperty("Message").GetString().Should().Be("Reply <script>");
        // The inbox entry must already be committed when its realtime preview arrives.
        Notification notification = await mail.Notifications.AsNoTracking().SingleAsync(n => n.UserId == user, ct);
        notification.Message.Should().Be("Reply <script>");
        notification.IsRead.Should().BeFalse();
        InquiryNotice comment = await db.Notices.SingleAsync(n => n.InquiryId == id && n.CommentId != null && n.Id != internalNote.Id, ct);
        await ExpectDeliveryAsync(mail, comment.Id, EmailStatus.Accepted, ct, "InquiryCommentAdded");
        await sink.ExpectMessageAsync(6, "New Comment on Your Inquiry", "Guest+Case@example.org", "Reply &lt;script&gt;", ct);
        (await mail.EmailOperations.AnyAsync(o => o.SourceId == internalNote.Id, ct)).Should().BeFalse();
        await streams.VerifyIsolationAsync(ct);
        // A second connection for the same account has no permission to read the inbox.
        string marker = Guid.NewGuid().ToString();
        await host.Services.GetRequiredService<ISseDispatcher>().SendToTenantAsync(
            tenant.Value, RealtimeEnvelope.Create("Notifications", marker, new { }), ct);
        (await StatusObservers.NextAsync(denied, ct)).GetProperty("Type").GetString().Should().Be(marker);
        await VerifyInboxAsync(host, tenant, owner, restricted, notification, ct);
    }

    private static async Task VerifyGuestReplyAsync(
        InquiriesDbContext db, NotificationsDbContext mail, HttpClient staff,
        StatusObservers streams, MailEvidence sink, CancellationToken ct)
    {
        const string address = "Anonymous+Reply@example.org";
        InquiryId guest = await SeedInquiryAsync(db, null, ct, address);
        string path = $"/v1/inquiries/{guest.Value}/comments";
        using HttpResponseMessage note = await staff.PostAsJsonAsync(path, new AddInquiryCommentRequest("Staff only", true), ct);
        note.StatusCode.Should().Be(HttpStatusCode.Created);
        await streams.ExpectInquiryAsync(guest.Value, "InquiryCommentAdded", ct);
        InquiryNotice internalNote = await db.Notices.SingleAsync(n => n.InquiryId == guest && n.CommentId != null, ct);

        using HttpResponseMessage reply = await staff.PostAsJsonAsync(path, new AddInquiryCommentRequest("Guest <reply>", false), ct);
        reply.StatusCode.Should().Be(HttpStatusCode.Created);
        InquiryNotice comment = await db.Notices.SingleAsync(n => n.InquiryId == guest && n.CommentId != null && n.Id != internalNote.Id, ct);
        await ExpectDeliveryAsync(mail, comment.Id, EmailStatus.Accepted, ct, "InquiryCommentAdded");
        await sink.ExpectMessageAsync(7, "New Comment on Your Inquiry", address, "Guest &lt;reply&gt;", ct);
        (await mail.EmailOperations.AnyAsync(o => o.SourceId == internalNote.Id, ct)).Should().BeFalse();
        await streams.VerifyIsolationAsync(ct);
    }

    private static async Task VerifyInboxAsync(
        JourneyHost host, TenantId tenant, HttpClient owner, HttpClient restricted, Notification notification, CancellationToken ct)
    {
        const string unread = "/v1/notifications/unread-count";
        using HttpResponseMessage denied = await restricted.GetAsync(unread, ct);
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.GetFromJsonAsync<JsonElement>(unread, ct)).GetProperty("count").GetInt32().Should().Be(1);
        using HttpResponseMessage read = await owner.PostAsync($"/v1/notifications/{notification.Id.Value}/read", null, ct);
        read.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.GetFromJsonAsync<JsonElement>(unread, ct)).GetProperty("count").GetInt32().Should().Be(0);

        // Archive is an internal command. Check ownership and the public history projection.
        using IServiceScope scope = host.Services.CreateScope();
        IServiceProvider services = scope.ServiceProvider;
        using IDisposable binding = services.GetRequiredService<ITenantContextFactory>().CreateScope(tenant);
        IMessageBus bus = services.GetRequiredService<IMessageBus>();
        Result wrongUser = await bus.InvokeAsync<Result>(new ArchiveNotificationCommand(notification.Id, Guid.NewGuid()), ct);
        wrongUser.IsFailure.Should().BeTrue();
        Result archived = await bus.InvokeAsync<Result>(new ArchiveNotificationCommand(notification.Id, notification.UserId), ct);
        archived.IsSuccess.Should().BeTrue();
        (await owner.GetFromJsonAsync<JsonElement>("/v1/notifications", ct)).GetProperty("items").GetArrayLength().Should().Be(0);
    }
}
