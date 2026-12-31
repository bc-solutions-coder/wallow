using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StackExchange.Redis;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Identity.Infrastructure.Repositories;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Contracts.RateLimiting;
using Wallow.Shared.Infrastructure.RateLimiting;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Results;
using Wallow.Tests.Common.Fixtures;
using Wolverine;

namespace Wallow.Identity.Tests.Infrastructure;

[Trait("Category", "Integration")]
public sealed class IdentityMailVaultTests(RedisFixture redis) : IClassFixture<RedisFixture>
{
    private readonly IMessageBus _bus = Substitute.For<IMessageBus>();
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);

    private async Task<ServiceProvider> BuildAsync()
    {
        string name = Guid.NewGuid().ToString("N");
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["FeatureManagement:Modules.Notifications"] = "true" }).Build());
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddDbContext<IdentityDbContext>(options => options.UseInMemoryDatabase(name));
        services.AddIdentityCore<WallowUser>().AddRoles<WallowRole>()
            .AddEntityFrameworkStores<IdentityDbContext>().AddDefaultTokenProviders();
        ConnectionMultiplexer connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        services.AddSingleton<IConnectionMultiplexer>(_ => connection);
        services.AddSingleton(_bus);
        services.AddScoped<IInvitationRepository, InvitationRepository>();
        services.AddScoped<IIdentityMailIssuer, IdentityMailVault>();
        services.AddScoped<IFixedWindowCounter, RedisFixedWindowCounter>();
        services.AddScoped<IPasswordlessService, PasswordlessService>();
        return services.BuildServiceProvider();
    }

    private static async Task<WallowUser> CreateUserAsync(IServiceProvider services)
    {
        WallowUser user = WallowUser.Create("Test", "User", $"person-{Guid.NewGuid():N}@example.org", TimeProvider.System);
        UserManager<WallowUser> users = services.GetRequiredService<UserManager<WallowUser>>();
        (await users.CreateAsync(user)).Succeeded.Should().BeTrue();
        return user;
    }

    [Fact]
    public async Task AdministrativeLockout_StopsPendingPasswordlessDeliveryAndSignIn()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider services = await BuildAsync();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        WallowUser user = await CreateUserAsync(scope.ServiceProvider);
        UserManager<WallowUser> users = scope.ServiceProvider.GetRequiredService<UserManager<WallowUser>>();
        List<MagicLinkRequestedEvent> events = [];
        await _bus.PublishAsync(Arg.Do<MagicLinkRequestedEvent>(events.Add));
        IPasswordlessService login = scope.ServiceProvider.GetRequiredService<IPasswordlessService>();
        IIdentityMailIssuer mail = scope.ServiceProvider.GetRequiredService<IIdentityMailIssuer>();
        (await login.SendMagicLinkAsync(user.Email!, ct)).IsSuccess.Should().BeTrue();
        Guid id = events.Single().EventId;
        MagicLinkRequestedEvent issued = (MagicLinkRequestedEvent)(await mail.FindAsync(id, ct))!.Event;

        (await users.SetLockoutEnabledAsync(user, true)).Succeeded.Should().BeTrue();
        (await users.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue)).Succeeded.Should().BeTrue();

        (await mail.FindAsync(id, ct)).Should().BeNull();
        (await login.ValidateMagicLinkAsync(issued.Token, ct)).IsFailure.Should().BeTrue();
        (await login.SendMagicLinkAsync(user.Email!, ct)).IsSuccess.Should().BeTrue();
        events.Should().ContainSingle();
    }

    [Fact]
    public async Task MagicLink_IsOpaqueAcrossScopes_ReplacesPreviousAndAllowsOnlyOneWinner()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider services = await BuildAsync();
        await using AsyncServiceScope sender = services.CreateAsyncScope();
        WallowUser user = await CreateUserAsync(sender.ServiceProvider);
        List<MagicLinkRequestedEvent> events = [];
        await _bus.PublishAsync(Arg.Do<MagicLinkRequestedEvent>(events.Add));
        IPasswordlessService login = sender.ServiceProvider.GetRequiredService<IPasswordlessService>();
        (await login.SendMagicLinkAsync(user.Email!, ct, "/return?token=sensitive")).IsSuccess.Should().BeTrue();
        await using AsyncServiceScope reader = services.CreateAsyncScope();
        IIdentityMailIssuer mail = reader.ServiceProvider.GetRequiredService<IIdentityMailIssuer>();
        events.Single().Token.Should().BeEmpty();
        events.Single().ReturnUrl.Should().BeNull();
        IdentityMailReceipt first = (await mail.FindAsync(events[0].EventId, ct))!;
        first.TenantId.Should().BeNull();
        first.Managed.Should().BeFalse();
        services.GetRequiredService<IConfiguration>()["Notifications:ManagedEmail:IdentityEnabled"] = "true";
        (await mail.FindAsync(first.OperationId, ct))!.Managed.Should().BeFalse();
        MagicLinkRequestedEvent old = (MagicLinkRequestedEvent)first.Event;
        old.ReturnUrl.Should().Be("/return?token=sensitive");
        (await login.SendMagicLinkAsync(user.Email!, ct)).IsSuccess.Should().BeTrue();
        (await mail.FindAsync(first.OperationId, ct)).Should().BeNull();
        (await login.ValidateMagicLinkAsync(old.Token, ct)).IsFailure.Should().BeTrue();

        IdentityMailReceipt next = (await mail.FindAsync(events[1].EventId, ct))!;
        services.GetRequiredService<IConfiguration>()["Notifications:ManagedEmail:IdentityEnabled"] = "false";
        next.Managed.Should().BeTrue();
        (await mail.FindAsync(next.OperationId, ct))!.Managed.Should().BeTrue();
        string token = ((MagicLinkRequestedEvent)next.Event).Token;
        string? protectedData = await services.GetRequiredService<IConnectionMultiplexer>().GetDatabase()
            .StringGetAsync($"identity:mail:receipt:{next.OperationId:N}");
        protectedData.Should().NotBeNullOrEmpty().And.NotContain(token).And.NotContain(user.Email!);
        async Task<Result<IdentityMailClaim>> RedeemAsync()
        {
            await using AsyncServiceScope instance = services.CreateAsyncScope();
            return await instance.ServiceProvider.GetRequiredService<IPasswordlessService>().ValidateMagicLinkAsync(token, ct);
        }

        Result<IdentityMailClaim>[] outcomes = await Task.WhenAll(RedeemAsync(), RedeemAsync());
        outcomes.Single(result => result.IsSuccess).Value.Should().Be(
            new IdentityMailClaim(next.OperationId, user.Id, user.Email!, user.SecurityStamp));
        (await mail.FindAsync(next.OperationId, ct)).Should().BeNull();
    }

    [Fact]
    public async Task Otp_WrongCodeDoesNotConsume_ConcurrentCorrectCodesConsumeOnce_ExpiryDoesNotSlide()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider services = await BuildAsync();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        WallowUser user = await CreateUserAsync(scope.ServiceProvider);
        IPasswordlessService login = scope.ServiceProvider.GetRequiredService<IPasswordlessService>();
        IIdentityMailIssuer mail = scope.ServiceProvider.GetRequiredService<IIdentityMailIssuer>();
        OtpCodeRequestedEvent? published = null;
        await _bus.PublishAsync(Arg.Do<OtpCodeRequestedEvent>(message => published = message));
        (await login.SendOtpAsync(user.Email!, ct)).IsSuccess.Should().BeTrue();
        published!.Code.Should().BeEmpty();
        IdentityMailReceipt issued = (await mail.FindAsync(published.EventId, ct))!;
        string code = ((OtpCodeRequestedEvent)issued.Event).Code;
        code.Should().HaveLength(6);
        (await login.ValidateOtpAsync(user.Email!, "wrong", ct)).IsFailure.Should().BeTrue();
        async Task<Result<IdentityMailClaim>> RedeemAsync()
        {
            await using AsyncServiceScope instance = services.CreateAsyncScope();
            return await instance.ServiceProvider.GetRequiredService<IPasswordlessService>().ValidateOtpAsync(user.Email!, code, ct);
        }

        Result<IdentityMailClaim>[] outcomes = await Task.WhenAll(RedeemAsync(), RedeemAsync());
        outcomes.Single(result => result.IsSuccess).Value.Should().Be(
            new IdentityMailClaim(issued.OperationId, user.Id, user.Email!, user.SecurityStamp));
        (await mail.FindAsync(issued.OperationId, ct)).Should().BeNull();

        (await login.SendOtpAsync(user.Email!, ct)).IsSuccess.Should().BeTrue();
        IdentityMailReceipt second = (await mail.FindAsync(published.EventId, ct))!;
        _clock.Advance(TimeSpan.FromMinutes(2));
        (await mail.FindAsync(second.OperationId, ct))!.ExpiresAt.Should().Be(second.ExpiresAt);
        _clock.Advance(TimeSpan.FromMinutes(4));
        (await mail.FindAsync(second.OperationId, ct)).Should().BeNull();
        (await login.ValidateOtpAsync(user.Email!, ((OtpCodeRequestedEvent)second.Event).Code, ct)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task VerificationAndReset_RespectCurrentStampAndCannotResurrectAnOlderGeneration()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider services = await BuildAsync();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        WallowUser user = await CreateUserAsync(scope.ServiceProvider);
        IIdentityMailIssuer mail = scope.ServiceProvider.GetRequiredService<IIdentityMailIssuer>();
        UserManager<WallowUser> users = scope.ServiceProvider.GetRequiredService<UserManager<WallowUser>>();
        string verify = await users.GenerateEmailConfirmationTokenAsync(user);
        EmailVerificationRequestedEvent confirmation = await mail.PrepareAsync(new EmailVerificationRequestedEvent
        {
            UserId = user.Id,
            FirstName = user.FirstName,
            Email = user.Email!,
            VerifyUrl = $"https://auth.example.org/verify?token={Uri.EscapeDataString(verify)}"
        }, user, verify);
        confirmation.VerifyUrl.Should().BeEmpty();
        (await mail.FindAsync(confirmation.EventId, ct)).Should().NotBeNull();
        IdentityMailClaim?[] claims = await Task.WhenAll(
            mail.TryClaimAsync(user.Id, "EmailVerificationRequested", verify),
            mail.TryClaimAsync(user.Id, "EmailVerificationRequested", verify));
        claims.Count(claim => claim?.OperationId == confirmation.EventId).Should().Be(1);
        (await users.ConfirmEmailAsync(user, verify)).Succeeded.Should().BeTrue();
        (await mail.FindAsync(confirmation.EventId, ct)).Should().BeNull();

        string reset = await users.GeneratePasswordResetTokenAsync(user);
        PasswordResetRequestedEvent first = new()
        {
            UserId = user.Id,
            Email = user.Email!,
            ResetToken = reset,
            ResetUrl = $"https://auth.example.org/{reset}"
        };
        await mail.RecordAsync(first, user, reset);
        (await mail.TryClaimAsync(user.Id, "PasswordResetRequested", reset))!.OperationId.Should().Be(first.EventId);
        string nextToken = await users.GeneratePasswordResetTokenAsync(user);
        PasswordResetRequestedEvent next = first with { EventId = Guid.NewGuid(), ResetToken = nextToken };
        await mail.RecordAsync(next, user, nextToken);
        await mail.ReleaseClaimAsync(user.Id, "PasswordResetRequested", first.EventId);
        (await mail.TryClaimAsync(user.Id, "PasswordResetRequested", reset)).Should().BeNull();
        (await mail.FindAsync(next.EventId, ct)).Should().NotBeNull();
        (await users.UpdateSecurityStampAsync(user)).Succeeded.Should().BeTrue();
        (await mail.FindAsync(next.EventId, ct)).Should().BeNull();
        (await mail.TryClaimAsync(user.Id, "PasswordResetRequested", nextToken)).Should().BeNull();
    }

    [Fact]
    public async Task Invitation_RenewalAndRevocationInvalidatePriorMail_ConcurrentAcceptanceConflicts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider services = await BuildAsync();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IIdentityMailIssuer mail = scope.ServiceProvider.GetRequiredService<IIdentityMailIssuer>();
        Guid owner = Guid.NewGuid();
        Invitation invitation = Invitation.Create(new TenantId(Guid.NewGuid()), "guest@example.org",
            _clock.GetUtcNow().AddDays(1), owner, _clock);
        db.Add(invitation);
        await db.SaveChangesAsync(ct);
        Task<InvitationCreatedEvent> IssueAsync() => mail.PrepareAsync(new InvitationCreatedEvent
        {
            InvitationId = invitation.Id.Value,
            Email = invitation.Email,
            Token = invitation.Token,
            TenantId = invitation.TenantId.Value,
            ExpiresAt = invitation.ExpiresAt
        });

        InvitationCreatedEvent original = await IssueAsync();
        original.Token.Should().BeEmpty();
        (await mail.FindAsync(original.EventId, ct)).Should().NotBeNull();
        invitation.Renew(_clock.GetUtcNow().AddDays(7), owner, _clock);
        await db.SaveChangesAsync(ct);
        (await mail.FindAsync(original.EventId, ct)).Should().BeNull();
        InvitationCreatedEvent replacement = await IssueAsync();
        (await mail.FindAsync(replacement.EventId, ct)).Should().NotBeNull();
        await using AsyncServiceScope other = services.CreateAsyncScope();
        IInvitationRepository contender = other.ServiceProvider.GetRequiredService<IInvitationRepository>();
        Invitation stale = (await contender.GetByTokenAsync(invitation.Token, ct))!;
        invitation.Revoke(owner, _clock);
        await db.SaveChangesAsync(ct);
        (await mail.FindAsync(replacement.EventId, ct)).Should().BeNull();
        stale.Accept(owner, _clock);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => contender.SaveChangesAsync(ct));
    }
}
