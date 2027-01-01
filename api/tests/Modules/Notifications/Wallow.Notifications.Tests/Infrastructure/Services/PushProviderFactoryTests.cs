using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;


namespace Wallow.Notifications.Tests.Infrastructure.Services;

public sealed class PushProviderFactoryTests : IDisposable
{
    private readonly ITenantPushConfigurationRepository _configRepository = Substitute.For<ITenantPushConfigurationRepository>();
    private readonly IPushCredentialEncryptor _encryptor = Substitute.For<IPushCredentialEncryptor>();
    private readonly IHttpClientFactory _httpClientFactory = Substitute.For<IHttpClientFactory>();
    private readonly ILoggerFactory _loggerFactory = Substitute.For<ILoggerFactory>();
    private readonly HttpClient _httpClient = new();
    private readonly PushProviderFactory _sut;

    public PushProviderFactoryTests()
    {
        _httpClientFactory.CreateClient(Arg.Any<string>()).Returns(_httpClient);
        _encryptor.Decrypt(Arg.Any<string>()).Returns("decrypted-credentials");
        _loggerFactory.CreateLogger(Arg.Any<string>()).Returns(Substitute.For<ILogger>());

        _sut = new PushProviderFactory(_configRepository, _encryptor, _httpClientFactory, _loggerFactory);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        (_loggerFactory as IDisposable)?.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task GetProviderAsync_WhenConfigIsNull_ReturnsLogPushProvider()
    {
        _configRepository
            .GetByPlatformAsync(PushPlatform.Fcm, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TenantPushConfiguration?>(null));

        IPushProvider result = await _sut.GetProviderAsync(DeviceRegistration.Register(UserId.New(), TenantId.New(), PushPlatform.Fcm, "token", DateTimeOffset.UtcNow));

        result.Should().BeOfType<LogPushProvider>();
    }

    [Theory]
    [InlineData(PushPlatform.Fcm)]
    [InlineData(PushPlatform.Apns)]
    public async Task LegacyRequestCannotFallBackFromManagedProfile(PushPlatform platform)
    {
        TenantId tenant = TenantId.New();
        PushProfile profile = new(tenant, platform, "profile", "revision", "fingerprint");
        TenantPushConfiguration managed = TenantPushConfiguration.CreateManaged(tenant, platform, profile, TimeProvider.System);
        _configRepository.GetByPlatformAsync(platform, Arg.Any<CancellationToken>()).Returns(managed);
        DeviceRegistration device = DeviceRegistration.Register(UserId.New(), tenant, platform, "token", DateTimeOffset.UtcNow);

        IPushProvider provider = await _sut.GetProviderAsync(device);
        PushMessage message = PushMessage.Create(tenant, device.UserId, "title", "body", TimeProvider.System);
        PushDeliveryResult result = await provider.SendAsync(message, device.Token, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        _encryptor.DidNotReceive().Decrypt(Arg.Any<string>());
        _httpClientFactory.DidNotReceive().CreateClient(Arg.Any<string>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyRequestCannotUseAnotherTenantOrPlatformCredentials(bool wrongTenant)
    {
        TenantId tenant = TenantId.New();
        TenantPushConfiguration config = TenantPushConfiguration.Create(
            wrongTenant ? TenantId.New() : tenant, wrongTenant ? PushPlatform.Apns : PushPlatform.Fcm, "encrypted", TimeProvider.System);
        _configRepository.GetByPlatformAsync(PushPlatform.Apns, Arg.Any<CancellationToken>()).Returns(config);
        DeviceRegistration device = DeviceRegistration.Register(UserId.New(), tenant, PushPlatform.Apns, "token", DateTimeOffset.UtcNow);

        IPushProvider provider = await _sut.GetProviderAsync(device);
        PushMessage message = PushMessage.Create(tenant, device.UserId, "title", "body", TimeProvider.System);
        PushDeliveryResult result = await provider.SendAsync(message, device.Token, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        _encryptor.DidNotReceive().Decrypt(Arg.Any<string>());
        _httpClientFactory.DidNotReceive().CreateClient(Arg.Any<string>());
    }

    [Fact]
    public async Task GetProviderAsync_WhenConfigIsDisabled_ReturnsLogPushProvider()
    {
        TenantPushConfiguration config = TenantPushConfiguration.Create(
            TenantId.New(), PushPlatform.Fcm, "encrypted", TimeProvider.System);
        config.Disable(TimeProvider.System);

        _configRepository
            .GetByPlatformAsync(PushPlatform.Fcm, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TenantPushConfiguration?>(config));

        IPushProvider result = await _sut.GetProviderAsync(DeviceRegistration.Register(UserId.New(), config.TenantId, PushPlatform.Fcm, "token", DateTimeOffset.UtcNow));

        result.Should().BeOfType<LogPushProvider>();
    }

    [Fact]
    public async Task GetProviderAsync_WhenFcmEnabled_ReturnsFcmPushProvider()
    {
        TenantPushConfiguration config = TenantPushConfiguration.Create(
            TenantId.New(), PushPlatform.Fcm, "encrypted", TimeProvider.System);

        _configRepository
            .GetByPlatformAsync(PushPlatform.Fcm, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TenantPushConfiguration?>(config));

        IPushProvider result = await _sut.GetProviderAsync(DeviceRegistration.Register(UserId.New(), config.TenantId, PushPlatform.Fcm, "token", DateTimeOffset.UtcNow));

        result.Should().BeOfType<FcmPushProvider>();
    }

    [Fact]
    public async Task GetProviderAsync_WhenApnsEnabled_ReturnsApnsPushProvider()
    {
        TenantPushConfiguration config = TenantPushConfiguration.Create(
            TenantId.New(), PushPlatform.Apns, "encrypted", TimeProvider.System);

        _configRepository
            .GetByPlatformAsync(PushPlatform.Apns, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TenantPushConfiguration?>(config));

        IPushProvider result = await _sut.GetProviderAsync(DeviceRegistration.Register(UserId.New(), config.TenantId, PushPlatform.Apns, "token", DateTimeOffset.UtcNow));

        result.Should().BeOfType<ApnsPushProvider>();
    }

    [Fact]
    public async Task GetProviderAsync_WhenWebPushEnabled_ReturnsWebPushPushProvider()
    {
        TenantPushConfiguration config = TenantPushConfiguration.Create(
            TenantId.New(), PushPlatform.WebPush, "encrypted", TimeProvider.System);

        _configRepository
            .GetByPlatformAsync(PushPlatform.WebPush, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TenantPushConfiguration?>(config));

        IPushProvider result = await _sut.GetProviderAsync(DeviceRegistration.Register(UserId.New(), config.TenantId, PushPlatform.WebPush, "token", DateTimeOffset.UtcNow));

        result.Should().BeOfType<WebPushPushProvider>();
    }

    [Fact]
    public async Task GetProviderAsync_WhenEnabled_DecryptsCredentials()
    {
        TenantPushConfiguration config = TenantPushConfiguration.Create(
            TenantId.New(), PushPlatform.Fcm, "encrypted-blob", TimeProvider.System);

        _configRepository
            .GetByPlatformAsync(PushPlatform.Fcm, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TenantPushConfiguration?>(config));

        await _sut.GetProviderAsync(DeviceRegistration.Register(UserId.New(), config.TenantId, PushPlatform.Fcm, "token", DateTimeOffset.UtcNow));

        _encryptor.Received(1).Decrypt("encrypted-blob");
    }

    [Fact]
    public async Task GetProviderAsync_WhenEnabledWithUnknownPlatform_ReturnsLogPushProvider()
    {
        PushPlatform unknownPlatform = (PushPlatform)999;
        TenantPushConfiguration config = TenantPushConfiguration.Create(
            TenantId.New(), unknownPlatform, "encrypted", TimeProvider.System);

        _configRepository
            .GetByPlatformAsync(unknownPlatform, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TenantPushConfiguration?>(config));

        IPushProvider result = await _sut.GetProviderAsync(DeviceRegistration.Register(UserId.New(), config.TenantId, unknownPlatform, "token", DateTimeOffset.UtcNow));

        result.Should().BeOfType<LogPushProvider>();
    }

    [Fact]
    public async Task GetProviderAsync_WhenEnabled_CreatesNamedHttpClient()
    {
        TenantPushConfiguration config = TenantPushConfiguration.Create(
            TenantId.New(), PushPlatform.Apns, "encrypted", TimeProvider.System);

        _configRepository
            .GetByPlatformAsync(PushPlatform.Apns, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TenantPushConfiguration?>(config));

        await _sut.GetProviderAsync(DeviceRegistration.Register(UserId.New(), config.TenantId, PushPlatform.Apns, "token", DateTimeOffset.UtcNow));

        _httpClientFactory.Received(1).CreateClient("Push_Apns");
    }
}
