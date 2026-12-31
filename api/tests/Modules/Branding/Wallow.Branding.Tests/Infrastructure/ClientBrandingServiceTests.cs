using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Branding.Application;
using Wallow.Branding.Application.DTOs;
using Wallow.Branding.Application.Interfaces;
using Wallow.Branding.Domain.Entities;
using Wallow.Branding.Infrastructure.Services;
using Wallow.Shared.Contracts.Storage;

namespace Wallow.Branding.Tests.Infrastructure;

public sealed class ClientBrandingServiceTests : IDisposable
{
    private readonly IClientBrandingRepository _repository;
    private readonly IStorageProvider _storageProvider;
    private readonly MemoryCache _cache;
    private readonly ClientBrandingService _sut;

    public ClientBrandingServiceTests()
    {
        _repository = Substitute.For<IClientBrandingRepository>();
        _storageProvider = Substitute.For<IStorageProvider>();
        _cache = new MemoryCache(new MemoryCacheOptions());
        _sut = new ClientBrandingService(_repository, Logos(), _cache);
    }

    private ClientLogoStorage Logos() => new(NullLogger<ClientLogoStorage>.Instance, _storageProvider);

    public void Dispose()
    {
        _cache.Dispose();
    }

    [Fact]
    public async Task GetBrandingAsync_WhenEntityNotFound_ReturnsNull()
    {
        _repository.FindCurrentAsync("unknown", Arg.Any<CancellationToken>())
            .Returns((ClientBranding?)null);

        ClientBrandingDto? result = await _sut.GetBrandingAsync("unknown", TestContext.Current.CancellationToken);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetBrandingAsync_WhenEntityExists_ReturnsDto()
    {
        ClientBranding entity = ClientBranding.Create("client-1", "My App", "Tagline");
        _repository.FindCurrentAsync("client-1", Arg.Any<CancellationToken>())
            .Returns(entity);

        ClientBrandingDto? result = await _sut.GetBrandingAsync("client-1", TestContext.Current.CancellationToken);

        result.Should().NotBeNull();
        result!.ClientId.Should().Be("client-1");
        result.DisplayName.Should().Be("My App");
        result.Tagline.Should().Be("Tagline");
        result.LogoUrl.Should().BeNull();
    }

    [Fact]
    public async Task StorageDisabled_DoesNotSignOrDiscardAnExistingLogo()
    {
        ClientBranding entity = ClientBranding.Create("app", "Portal", logoStorageKey: "old.png");
        _repository.FindCurrentAsync("app", Arg.Any<CancellationToken>()).Returns(entity);
        ClientBrandingService service = new(_repository, new ClientLogoStorage(NullLogger<ClientLogoStorage>.Instance), _cache);
        ClientBrandingDto? result = await service.GetBrandingAsync("app", TestContext.Current.CancellationToken);
        result!.DisplayName.Should().Be("Portal");
        result.LogoUrl.Should().BeNull();
        entity.LogoStorageKey.Should().Be("old.png");
    }

    [Fact]
    public async Task GetBrandingAsync_WhenEntityHasLogo_GeneratesPresignedUrl()
    {
        ClientBranding entity = ClientBranding.Create("client-1", "My App", logoStorageKey: "logos/key.png");
        _repository.FindCurrentAsync("client-1", Arg.Any<CancellationToken>())
            .Returns(entity);
        _storageProvider.GetPresignedUrlAsync("logos/key.png", Arg.Any<TimeSpan>(), false, Arg.Any<CancellationToken>())
            .Returns("https://cdn.example.com/logos/key.png?signed");

        ClientBrandingDto? result = await _sut.GetBrandingAsync("client-1", TestContext.Current.CancellationToken);

        result.Should().NotBeNull();
        result!.LogoUrl.Should().Be("https://cdn.example.com/logos/key.png?signed");
    }

    [Fact]
    public async Task GetBrandingAsync_OnAnotherInstance_NeverReturnsTheDisplacedLogoOrAnOldMiss()
    {
        using MemoryCache second = new(new MemoryCacheOptions());
        ClientBrandingService other = new(_repository, Logos(), second);
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClientBranding? row = null;
        _repository.FindCurrentAsync("app", Arg.Any<CancellationToken>()).Returns(_ => row);
        _storageProvider.GetPresignedUrlAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), false, Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<string>());

        (await other.GetBrandingAsync("app", ct)).Should().BeNull();
        row = ClientBranding.Create("app", "Old", logoStorageKey: "one.png");
        (await other.GetBrandingAsync("app", ct))!.LogoUrl.Should().Be("one.png");
        (await _sut.GetBrandingAsync("app", ct))!.LogoUrl.Should().Be("one.png");

        row = ClientBranding.Create("app", "New", logoStorageKey: "two.png");
        _sut.InvalidateCache("app");
        (await other.GetBrandingAsync("app", ct))!.LogoUrl.Should().Be("two.png");
        row = null;
        (await other.GetBrandingAsync("app", ct)).Should().BeNull();
    }

    [Fact]
    public async Task GetBrandingAsync_HotKeyRefreshesTheSignatureBeforeExpiry()
    {
        CacheClock clock = new();
        using MemoryCache cache = new(new MemoryCacheOptions { Clock = clock });
        ClientBrandingService service = new(_repository, Logos(), cache);
        _repository.FindCurrentAsync("app", Arg.Any<CancellationToken>())
            .Returns(ClientBranding.Create("app", "New", logoStorageKey: "logo.png"));
        int signatures = 0;
        _storageProvider.GetPresignedUrlAsync("logo.png", TimeSpan.FromHours(1), false, Arg.Any<CancellationToken>())
            .Returns(_ => $"signed-{++signatures}");

        for (int minute = 0; minute <= 60; minute++)
        {
            ClientBrandingDto? result = await service.GetBrandingAsync("app", TestContext.Current.CancellationToken);
            result!.LogoUrl.Should().Be($"signed-{1 + minute / 5}");
            clock.UtcNow = clock.UtcNow.AddMinutes(1);
        }
    }

    private sealed class CacheClock : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    [Fact]
    public async Task GetBrandingAsync_WhenEntityHasThemeJson_ReturnsDtoWithTheme()
    {
        ClientBranding entity = ClientBranding.Create("client-1", "My App", themeJson: "{\"primary\":\"#000\"}");
        _repository.FindCurrentAsync("client-1", Arg.Any<CancellationToken>())
            .Returns(entity);

        ClientBrandingDto? result = await _sut.GetBrandingAsync("client-1", TestContext.Current.CancellationToken);

        result.Should().NotBeNull();
        result!.ThemeJson.Should().Be("{\"primary\":\"#000\"}");
    }

    [Fact]
    public async Task InvalidateCache_ForcesRefreshOnNextCall()
    {
        _repository.FindCurrentAsync("app", Arg.Any<CancellationToken>())
            .Returns(ClientBranding.Create("app", "My App", logoStorageKey: "logo.png"));
        _storageProvider.GetPresignedUrlAsync("logo.png", TimeSpan.FromHours(1), false, Arg.Any<CancellationToken>())
            .Returns("first", "second");

        (await _sut.GetBrandingAsync("app", TestContext.Current.CancellationToken))!.LogoUrl.Should().Be("first");
        _sut.InvalidateCache("app");
        (await _sut.GetBrandingAsync("app", TestContext.Current.CancellationToken))!.LogoUrl.Should().Be("second");
    }
}
