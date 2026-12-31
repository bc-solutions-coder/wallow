using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Infrastructure.Options;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Infrastructure.RateLimiting;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class PasswordlessServiceTests
{
    private readonly IDatabase _redis;
    private readonly IMessageBus _messageBus;
    private readonly UserManager<WallowUser> _userManager;
    private readonly PasswordlessService _sut;
    private readonly IIdentityMailIssuer _mail = Substitute.For<IIdentityMailIssuer>();
    private readonly PasswordlessOptions _options;
    private readonly Guid _tenantId = Guid.NewGuid();

    public PasswordlessServiceTests()
    {
        IConnectionMultiplexer mux = Substitute.For<IConnectionMultiplexer>();
        _redis = Substitute.For<IDatabase>();
        mux.GetDatabase(Arg.Any<int>(), Arg.Any<object>()).Returns(_redis);
        _messageBus = Substitute.For<IMessageBus>();
        _userManager = Substitute.For<UserManager<WallowUser>>(
            Substitute.For<IUserStore<WallowUser>>(), null, null, null, null, null, null, null, null);
        TenantContext tc = new(); tc.SetTenant(new TenantId(_tenantId));
        _options = new() { RateLimitMaxRequests = 3, RateLimitWindow = TimeSpan.FromMinutes(15), MagicLinkTtl = TimeSpan.FromMinutes(10), OtpTtl = TimeSpan.FromMinutes(5) };
        _sut = new PasswordlessService(_mail, _messageBus, _userManager, Options.Create(_options), NullLogger<PasswordlessService>.Instance, new RedisFixedWindowCounter(mux));
    }


    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task SendOtp_UsesConfiguredCap(long count, bool allowed)
    {
        _options.RateLimitMaxRequests = 2;
        _options.RateLimitWindow = TimeSpan.FromMinutes(9);
        _redis.StringIncrementAsync("pwdless:rate:r@t.com", 1, CommandFlags.None).Returns(count);

        Result result = await _sut.SendOtpAsync("r@t.com", CancellationToken.None);

        result.IsSuccess.Should().Be(allowed);
        if (!allowed)
        {
            result.Error.Code.Should().Be("RateLimit.Exceeded");
            result.Error.RetryAfter.Should().Be(TimeSpan.FromMinutes(9));
        }
    }

    [Theory]
    [InlineData(41, 41)]
    [InlineData(null, 900)]
    [InlineData(0, 900)]
    [InlineData(-1, 900)]
    public async Task SendMagicLink_UsesRemainingDelay(int? ttlSeconds, int expectedSeconds)
    {
        _redis.StringIncrementAsync("pwdless:rate:r@t.com", 1, CommandFlags.None).Returns(4L);
        _redis.KeyTimeToLiveAsync("pwdless:rate:r@t.com").Returns(ttlSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null);

        Result result = await _sut.SendMagicLinkAsync("r@t.com", CancellationToken.None);

        result.Error.Code.Should().Be("RateLimit.Exceeded");
        result.Error.RetryAfter.Should().Be(TimeSpan.FromSeconds(expectedSeconds));
    }

    [Fact]
    public async Task SendOtp_FirstAttemptUsesConfiguredWindow()
    {
        _options.RateLimitWindow = TimeSpan.FromMinutes(9);
        _redis.StringIncrementAsync("pwdless:rate:r@t.com", 1, CommandFlags.None).Returns(1L);

        (await _sut.SendOtpAsync("r@t.com", CancellationToken.None)).IsSuccess.Should().BeTrue();

        await _redis.Received().KeyExpireAsync("pwdless:rate:r@t.com", TimeSpan.FromMinutes(9), ExpireWhen.Always, CommandFlags.None);
    }

    [Fact]
    public async Task SendMagicLink_RateLimited_Fails()
    {
        _redis.StringIncrementAsync(Arg.Any<RedisKey>(), Arg.Any<long>(), Arg.Any<CommandFlags>()).Returns(4L);
        Result r = await _sut.SendMagicLinkAsync("r@t.com", CancellationToken.None);
        r.IsFailure.Should().BeTrue();
        r.Error.Code.Should().Be(SharedErrors.RateLimitExceeded.Code);
        r.Error.RetryAfter.Should().Be(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public async Task SendMagicLink_UserNotFound_ReturnsSuccess()
    {
        _redis.StringIncrementAsync(Arg.Any<RedisKey>(), Arg.Any<long>(), Arg.Any<CommandFlags>()).Returns(1L);
        _userManager.FindByEmailAsync("no@t.com").Returns((WallowUser?)null);
        Result r = await _sut.SendMagicLinkAsync("no@t.com", CancellationToken.None);
        r.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task SendMagicLink_UserExists_Sends()
    {
        _redis.StringIncrementAsync(Arg.Any<RedisKey>(), Arg.Any<long>(), Arg.Any<CommandFlags>()).Returns(1L);
        WallowUser user = WallowUser.Create("A", "B", "f@t.com", TimeProvider.System);
        _userManager.FindByEmailAsync("f@t.com").Returns(user);
        Result r = await _sut.SendMagicLinkAsync("f@t.com", CancellationToken.None);
        r.IsSuccess.Should().BeTrue();
        await _messageBus.Received(1).PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task ValidateMagicLink_BadFormat_Fails()
    {
        Result<IdentityMailClaim> r = await _sut.ValidateMagicLinkAsync("nodots", CancellationToken.None);
        r.IsFailure.Should().BeTrue();
        r.Error.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
    }

    [Fact]
    public async Task ValidateMagicLink_InvalidOperation_Fails()
    {
        Result<IdentityMailClaim> r = await _sut.ValidateMagicLinkAsync("raw.badsig", CancellationToken.None);
        r.IsFailure.Should().BeTrue();
        r.Error.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
    }

    [Fact]
    public async Task SendOtp_RateLimited_Fails()
    {
        _redis.StringIncrementAsync(Arg.Any<RedisKey>(), Arg.Any<long>(), Arg.Any<CommandFlags>()).Returns(4L);
        Result r = await _sut.SendOtpAsync("o@t.com", CancellationToken.None);
        r.IsFailure.Should().BeTrue();
        r.Error.Code.Should().Be(SharedErrors.RateLimitExceeded.Code);
        r.Error.RetryAfter.Should().Be(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public async Task SendOtp_UserNotFound_ReturnsSuccess()
    {
        _redis.StringIncrementAsync(Arg.Any<RedisKey>(), Arg.Any<long>(), Arg.Any<CommandFlags>()).Returns(1L);
        _userManager.FindByEmailAsync("no@t.com").Returns((WallowUser?)null);
        Result r = await _sut.SendOtpAsync("no@t.com", CancellationToken.None);
        r.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task SendOtp_UserExists_Sends()
    {
        _redis.StringIncrementAsync(Arg.Any<RedisKey>(), Arg.Any<long>(), Arg.Any<CommandFlags>()).Returns(1L);
        WallowUser user = WallowUser.Create("A", "B", "o@t.com", TimeProvider.System);
        _userManager.FindByEmailAsync("o@t.com").Returns(user);
        Result r = await _sut.SendOtpAsync("o@t.com", CancellationToken.None);
        r.IsSuccess.Should().BeTrue();
        await _messageBus.Received(1).PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task ValidateOtp_Expired_Fails()
    {
        WallowUser user = WallowUser.Create("A", "B", "u@t.com", TimeProvider.System);
        _userManager.FindByEmailAsync("u@t.com").Returns(user);
        Result<IdentityMailClaim> result = await _sut.ValidateOtpAsync("u@t.com", "123456", CancellationToken.None);
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(IdentityErrors.AuthOtpInvalid.Code);
    }

    [Fact]
    public async Task ValidateOtp_ValidCode_UsesAccountScopedClaim()
    {
        WallowUser user = WallowUser.Create("A", "B", "u@t.com", TimeProvider.System);
        _userManager.FindByEmailAsync("U@t.com").Returns(user);
        IdentityMailClaim claim = new(Guid.NewGuid(), user.Id, user.Email!, "original-stamp");
        _mail.TryClaimAsync(user.Id, "OtpCodeRequested", "123456").Returns(claim);
        Result<IdentityMailClaim> r = await _sut.ValidateOtpAsync("U@t.com", "123456", CancellationToken.None);
        r.IsSuccess.Should().BeTrue();
        r.Value.Should().Be(claim);
    }
}
