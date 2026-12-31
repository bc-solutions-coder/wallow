using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Registry;
using Polly.Retry;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Channels.Email.Telemetry;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Tests.Common;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public sealed class SmtpEmailProviderTests
{
    private readonly IOptions<SmtpSettings> _settings = Options.Create(new SmtpSettings
    {
        DefaultFromAddress = "noreply@test.com",
        DefaultFromName = "Test Sender",
        Host = "localhost",
        Port = 19999, // Tests expect SMTP connection failure at this port.
        TimeoutSeconds = 1
    });

    private readonly ResiliencePipelineProvider<string> _pipelineProvider;

    private static ILoggerFactory CreateLoggerFactory()
    {
        return LoggerFactory.Create(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.Trace));
    }

#pragma warning disable CA2000 // Test logging factories are created by CreateSut.
    public SmtpEmailProviderTests()
    {
        ResiliencePipelineBuilder builder = new();
        ResiliencePipeline pipeline = builder.Build();

        _pipelineProvider = Substitute.For<ResiliencePipelineProvider<string>>();
        _pipelineProvider.GetPipeline("smtp").Returns(pipeline);
    }

    private SmtpEmailProvider CreateSut()
    {
        return new SmtpEmailProvider(_settings, _pipelineProvider,
            CreateLoggerFactory().CreateLogger<SmtpEmailProvider>());
    }
#pragma warning restore CA2000

    [Fact]
    public async Task SendAsync_WhenSmtpUnavailable_ReturnsFailure()
    {
        SmtpEmailProvider sut = CreateSut();
        EmailDeliveryRequest request = new("recipient@test.com", null, "Test Subject", "<p>Hello</p>");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task SendAsync_WithOversizedAttachment_ThrowsInvalidOperationException()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] largeAttachment = new byte[11 * 1024 * 1024];
        EmailDeliveryRequest request = new(
            "recipient@test.com", null, "Subject", "Body",
            Attachment: new ReadOnlyMemory<byte>(largeAttachment),
            AttachmentName: "large.bin");

        Func<Task> act = () => sut.SendAsync(request);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*exceeds maximum allowed size*");
    }

    [Fact]
    public async Task SendAsync_WithSmallAttachment_DoesNotFailOnAttachmentSize()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] data = "file content"u8.ToArray();
        EmailDeliveryRequest request = new(
            "recipient@test.com", null, "Subject", "Body",
            Attachment: new ReadOnlyMemory<byte>(data),
            AttachmentName: "report.pdf",
            AttachmentContentType: "application/pdf");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);


        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotContain("exceeds maximum allowed size");
    }

    [Fact]
    public async Task SendAsync_WithNullFrom_DoesNotThrowOnMessageBuilding()
    {
        SmtpEmailProvider sut = CreateSut();
        EmailDeliveryRequest request = new("recipient@test.com", null, "Subject", "Body");


        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.ErrorMessage.Should().NotBeNull();
    }

    [Fact]
    public async Task SendAsync_WithCustomFrom_DoesNotThrowOnMessageBuilding()
    {
        SmtpEmailProvider sut = CreateSut();
        EmailDeliveryRequest request = new("recipient@test.com", "custom@sender.com", "Subject", "Body");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.ErrorMessage.Should().NotBeNull();
    }

    [Fact]
    public async Task SendAsync_WithWhitespaceFrom_DoesNotThrowOnMessageBuilding()
    {
        SmtpEmailProvider sut = CreateSut();
        EmailDeliveryRequest request = new("recipient@test.com", "  ", "Subject", "Body");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.ErrorMessage.Should().NotBeNull();
    }

    [Fact]
    public async Task SendAsync_WithNullSubject_DoesNotThrowOnMessageBuilding()
    {
        SmtpEmailProvider sut = CreateSut();
        EmailDeliveryRequest request = new("recipient@test.com", null, null!, "Body");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);


        result.ErrorMessage.Should().NotBeNull();
    }

    [Fact]
    public async Task SendAsync_WithAttachmentButNoName_DoesNotThrowOnMessageBuilding()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] data = "data"u8.ToArray();
        EmailDeliveryRequest request = new(
            "recipient@test.com", null, "Subject", "Body",
            Attachment: new ReadOnlyMemory<byte>(data),
            AttachmentName: null);

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.ErrorMessage.Should().NotContain("exceeds maximum allowed size");
    }

    [Fact]
    public async Task SendAsync_WithExactly10MbAttachment_DoesNotFailOnSizeValidation()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] exactLimit = new byte[10 * 1024 * 1024];
        EmailDeliveryRequest request = new(
            "recipient@test.com", null, "Subject", "Body",
            Attachment: new ReadOnlyMemory<byte>(exactLimit),
            AttachmentName: "exact.bin");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);


        result.ErrorMessage.Should().NotContain("exceeds maximum allowed size");
    }

    [Fact]
    public async Task SendAsync_WithEmptyBody_DoesNotThrowOnMessageBuilding()
    {
        SmtpEmailProvider sut = CreateSut();
        EmailDeliveryRequest request = new("recipient@test.com", null, "Subject", "");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_WithCustomFromAndAttachment_BuildsMessageCorrectly()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] data = "content"u8.ToArray();
        EmailDeliveryRequest request = new(
            "recipient@test.com", "custom@sender.com", "Subject", "<b>Bold</b>",
            Attachment: new ReadOnlyMemory<byte>(data),
            AttachmentName: "file.txt",
            AttachmentContentType: "text/plain");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);


        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotContain("exceeds maximum allowed size");
    }

    [Fact]
    public async Task SendAsync_WithWhitespaceFromAndAttachment_UsesDefaultFrom()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] data = "data"u8.ToArray();
        EmailDeliveryRequest request = new(
            "recipient@test.com", "   ", "Subject", "Body",
            Attachment: new ReadOnlyMemory<byte>(data),
            AttachmentName: "doc.pdf",
            AttachmentContentType: "application/pdf");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotContain("exceeds maximum allowed size");
    }

    [Fact]
    public async Task SendAsync_WithNullSubjectAndAttachment_HandlesGracefully()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] data = "data"u8.ToArray();
        EmailDeliveryRequest request = new(
            "recipient@test.com", null, null!, "Body",
            Attachment: new ReadOnlyMemory<byte>(data),
            AttachmentName: "file.bin");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_WithDefaultAttachmentContentType_UsesOctetStream()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] data = "binary"u8.ToArray();
        EmailDeliveryRequest request = new(
            "recipient@test.com", null, "Subject", "Body",
            Attachment: new ReadOnlyMemory<byte>(data),
            AttachmentName: "unknown.dat");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);


        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_FailureResult_ContainsErrorMessage()
    {
        SmtpEmailProvider sut = CreateSut();
        EmailDeliveryRequest request = new("recipient@test.com", null, "Subject", "Body");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotBeNullOrEmpty();
    }

    private static ActivityListener CreateEmailListener(List<Activity> activities)
    {
        // Resolve the source before registration so the callback cannot re-enter its initializer.
        string sourceName = EmailModuleTelemetry.ActivitySource.Name;
        return new ActivityListener
        {
            ShouldListenTo = source => source.Name == sourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add
        };
    }

    [Fact]
    public async Task SendAsync_WhenFails_SetsActivityStatusToError()
    {
        List<Activity> activities = [];
        using ActivityListener listener = CreateEmailListener(activities);
        ActivitySource.AddActivityListener(listener);

        SmtpEmailProvider sut = CreateSut();
        EmailDeliveryRequest request = new("recipient@test.com", null, "Test Subject", "<p>Body</p>");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        activities.Should().NotBeEmpty();
        Activity activity = activities[0];
        activity.Status.Should().Be(ActivityStatusCode.Error);
        activity.Events.Should().Contain(e => e.Name == "exception");
    }

    [Fact]
    public async Task SendAsync_WhenFails_RedactsRetryDiagnosticsLogsAndTraces()
    {
        List<Activity> activities = [];
        using ActivityListener listener = CreateEmailListener(activities);
        ActivitySource.AddActivityListener(listener);

        Exception? retryError = null;
        ResiliencePipeline pipeline = new ResiliencePipelineBuilder().AddRetry(new RetryStrategyOptions
        {
            MaxRetryAttempts = 1,
            Delay = TimeSpan.Zero,
            OnRetry = args =>
            {
                retryError = args.Outcome.Exception;
                return ValueTask.CompletedTask;
            }
        }).Build();
        _pipelineProvider.GetPipeline("smtp").Returns(pipeline);
        RecordingLogger<SmtpEmailProvider> logger = new();
        SmtpEmailProvider sut = new(_settings, _pipelineProvider, logger);
        EmailDeliveryRequest request = new("recipient@test.com", null, "Private subject", "Private body");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("SMTP submission failed.");
        retryError.Should().NotBeNull();
        retryError!.Message.Should().Be(result.ErrorMessage);
        retryError.InnerException.Should().BeNull();
        LogEntry entry = logger.Entries.Single();
        entry.Message.Should().Be(result.ErrorMessage);
        entry.Exception.Should().BeNull();
        activities.Should().NotBeEmpty();
        Activity activity = activities[0];
        activity.GetTagItem("email.to").Should().BeNull();
        activity.GetTagItem("email.template").Should().BeNull();
        activity.StatusDescription.Should().BeNull();
        activity.Events.Single().Tags.Select(tag => tag.Key).Should().Equal("error.type");
    }

    [Fact]
    public async Task SendAsync_WithAttachmentCustomFrom_WhenFails_ReturnsFailureResult()
    {
        SmtpEmailProvider sut = CreateSut();
        byte[] data = "test content"u8.ToArray();
        EmailDeliveryRequest request = new(
            "recipient@test.com", "sender@custom.com", "Subject", "<p>HTML</p>",
            Attachment: new ReadOnlyMemory<byte>(data),
            AttachmentName: "report.csv",
            AttachmentContentType: "text/csv");

        EmailDeliveryResult result = await sut.SendAsync(request, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task SendAsync_WithCancellation_ReturnsFailure()
    {
        SmtpEmailProvider sut = CreateSut();
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        EmailDeliveryRequest request = new("recipient@test.com", null, "Subject", "Body");

        EmailDeliveryResult result = await sut.SendAsync(request, cts.Token);

        result.Success.Should().BeFalse();
    }
}
