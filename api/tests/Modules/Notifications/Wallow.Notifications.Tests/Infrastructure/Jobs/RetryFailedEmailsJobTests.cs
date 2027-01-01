using Microsoft.Extensions.Logging;
using Wallow.Notifications.Infrastructure.Jobs;

namespace Wallow.Notifications.Tests.Infrastructure.Jobs;

public class RetryFailedEmailsJobTests
{
    [Fact]
    public async Task PersistedJobCompletesWithAWarningWithoutResolvingATransportOrReadingMail()
    {
        ILogger<RetryFailedEmailsJob> logger = Substitute.For<ILogger<RetryFailedEmailsJob>>();
        logger.IsEnabled(LogLevel.Warning).Returns(true);
        RetryFailedEmailsJob job = new(logger);

        await job.ExecuteAsync(TestContext.Current.CancellationToken);

        logger.ReceivedCalls().Should().ContainSingle(call =>
            call.GetMethodInfo().Name == nameof(ILogger.Log) &&
            call.GetArguments()[2]!.ToString()!.Contains("Reconcile legacy failures", StringComparison.Ordinal));
    }
}
