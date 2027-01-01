using Microsoft.Extensions.Logging;
using Wallow.Notifications.Infrastructure.Jobs;
using Wallow.Tests.Common;

namespace Wallow.Notifications.Tests.Infrastructure.Jobs;

public class RetryFailedEmailsJobTests
{
    [Fact]
    public async Task PersistedJobCompletesWithAWarningWithoutResolvingATransportOrReadingMail()
    {
        RecordingLogger<RetryFailedEmailsJob> logger = new();
        RetryFailedEmailsJob job = new(logger);

        await job.ExecuteAsync(TestContext.Current.CancellationToken);

        LogEntry entry = logger.Entries.Should().ContainSingle().Which;
        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().Contain("Reconcile legacy failures");
    }
}
