using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Infrastructure.Services;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public class EmailProviderAdapterTests
{
    private readonly IEmailProvider _emailProvider = Substitute.For<IEmailProvider>();
    private readonly EmailProviderAdapter _adapter;

    public EmailProviderAdapterTests()
    {
        _adapter = new EmailProviderAdapter(_emailProvider);
    }

    [Fact]
    public async Task SendAsync_WhenProviderSucceeds_CompletesSuccessfully()
    {
        _emailProvider
            .SendAsync(Arg.Any<EmailDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(new EmailDeliveryResult(true, null));

        Func<Task> act = () => _adapter.SendAsync("user@test.com", null, "Subject", "Body");

        await act.Should().NotThrowAsync();
        await _emailProvider.Received(1).SendAsync(
            Arg.Is<EmailDeliveryRequest>(r =>
                r.To == "user@test.com" &&
                r.Subject == "Subject" &&
                r.Body == "Body"),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ProviderFailure_DoesNotExposeRecipientOrDiagnostics(bool attachment, bool throws)
    {
        const string sensitive = "provider diagnostic including user@test.com and a private token";
        _emailProvider
            .SendAsync(Arg.Any<EmailDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(throws
                ? Task.FromException<EmailDeliveryResult>(new IOException(sensitive))
                : Task.FromResult(new EmailDeliveryResult(false, sensitive)));

        Func<Task> act = () => attachment
            ? _adapter.SendWithAttachmentAsync("user@test.com", null, "Subject", "Body", [1, 2, 3], "file.pdf")
            : _adapter.SendAsync("user@test.com", null, "Subject", "Body");

        InvalidOperationException failure = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        failure.Message.Should().Be("Legacy email submission failed.");
        failure.InnerException.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_WithFromAddress_PassesFromToProvider()
    {
        _emailProvider
            .SendAsync(Arg.Any<EmailDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(new EmailDeliveryResult(true, null));

        await _adapter.SendAsync("to@test.com", "from@test.com", "Subject", "Body", TestContext.Current.CancellationToken);

        await _emailProvider.Received(1).SendAsync(
            Arg.Is<EmailDeliveryRequest>(r => r.From == "from@test.com"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendWithAttachmentAsync_WhenProviderSucceeds_CompletesSuccessfully()
    {
        _emailProvider
            .SendAsync(Arg.Any<EmailDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(new EmailDeliveryResult(true, null));

        byte[] attachment = new byte[] { 1, 2, 3 };

        Func<Task> act = () => _adapter.SendWithAttachmentAsync(
            "user@test.com", null, "Subject", "Body", attachment, "file.pdf");

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Cancellation_PreservesTheCallerTokenWithoutProviderDiagnostics()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _emailProvider
            .SendAsync(Arg.Any<EmailDeliveryRequest>(), ct)
            .Returns(Task.FromException<EmailDeliveryResult>(new OperationCanceledException("private diagnostic", ct)));

        Func<Task> act = () => _adapter.SendAsync("user@test.com", null, "Subject", "Body", ct);
        OperationCanceledException failure = (await act.Should().ThrowAsync<OperationCanceledException>()).Which;
        failure.CancellationToken.Should().Be(ct);
        failure.ToString().Should().NotContain("private diagnostic");
    }
}
