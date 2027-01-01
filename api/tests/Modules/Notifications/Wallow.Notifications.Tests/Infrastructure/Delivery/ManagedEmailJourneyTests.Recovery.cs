using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed partial class ManagedEmailJourneyTests
{
    private sealed class AfterAcceptance
    {
        public Action<HttpResponseMessage>? Once { get; set; }
    }

    private sealed class LostAcknowledgement(AfterAcceptance failure) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.OK && failure.Once is { } inject)
            {
                failure.Once = null;
                inject(response);
            }
            return response;
        }
    }

    private static async Task VerifyUncertainSendsAsync(IServiceProvider services, NotificationsDbContext db,
        ManagedEmail original, Clock clock, CancellationToken ct)
    {
        using HttpClient sink = new() { BaseAddress = new Uri("http://apprise-mailpit:8025/api/v1/") };
        AfterAcceptance failure = services.GetRequiredService<AfterAcceptance>();
        foreach (string scenario in new[] { "cancel", "ambiguous" })
        {
            HashSet<string> before = await ReadIdsAsync(sink, ct);
            string recipient = scenario + "@example.org";
            ManagedEmail request = original with { SourceId = Guid.NewGuid(), Destinations = [new(recipient)] };
            EmailSubmission submission = await SubmitAsync(services, request, ct);
            submission.Status.Should().Be(SubmissionStatus.Recorded);
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            failure.Once = response =>
            {
                if (scenario == "cancel")
                {
                    stop.Cancel();
                }
                else
                {
                    response.StatusCode = HttpStatusCode.FailedDependency;
                }
            };
            using EmailDispatchWorker worker = ActivatorUtilities.CreateInstance<EmailDispatchWorker>(services);
            try
            {
                await worker.RunOnceAsync(stop.Token);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                // A crash before saving the response leaves a durable dispatch reservation.
            }
            failure.Once.Should().BeNull();
            clock.Now = clock.Now.AddMinutes(2);
            using EmailDispatchWorker restarted = ActivatorUtilities.CreateInstance<EmailDispatchWorker>(services);
            await restarted.RunOnceAsync(ct);
            (await SubmitAsync(services, request, ct)).Status.Should().Be(SubmissionStatus.Duplicate);
            await restarted.RunOnceAsync(ct);
            (await db.EmailMessages.SingleAsync(m => m.OperationId == submission.OperationId, ct)).Status
                .Should().Be(EmailStatus.Unknown);
            HashSet<string> after = await ReadIdsAsync(sink, ct);
            after.Should().HaveCount(before.Count + 1);
            string id = after.Except(before).Single();
            await using Stream raw = await sink.GetStreamAsync($"message/{id}/raw", ct);
            using MimeMessage mail = await MimeMessage.LoadAsync(raw, ct);
            mail.Headers["Received"].Should().Contain($"for <{recipient}>;");
            mail.To.Mailboxes.Single().Address.Should().Be(recipient);
        }
    }
}
