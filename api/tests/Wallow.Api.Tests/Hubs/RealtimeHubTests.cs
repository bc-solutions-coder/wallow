using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Api.Hubs;
using Wallow.Api.Services;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Hubs;

public sealed class RealtimeHubTests : IDisposable
{
    private readonly IPresenceService _presenceService = Substitute.For<IPresenceService>();
    private readonly IRealtimeDispatcher _dispatcher = Substitute.For<IRealtimeDispatcher>();
    private readonly ITenantContext _tenantContext = Substitute.For<ITenantContext>();
    private readonly RealtimeConnectionRegistry _connectionRegistry = Substitute.For<RealtimeConnectionRegistry>();
    private readonly RealtimeHub _hub;

    private readonly IHubCallerClients _clients = Substitute.For<IHubCallerClients>();
    private readonly IGroupManager _groups = Substitute.For<IGroupManager>();
    private readonly HubCallerContext _context = Substitute.For<HubCallerContext>();

    private static readonly Guid _tenantGuid = TestConstants.TestTenantId;

    public RealtimeHubTests()
    {
        _tenantContext.TenantId.Returns(TenantId.Create(_tenantGuid));

        _hub = new RealtimeHub(
            _presenceService,
            _dispatcher,
            _tenantContext,
            _connectionRegistry,
            NullLogger<RealtimeHub>.Instance)
        {
            Clients = _clients,
            Groups = _groups,
            Context = _context
        };
    }

    private void SetupAuthenticatedUser(string userId)
    {
        ClaimsIdentity identity = new("test");
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId));
        identity.AddClaim(new Claim("org_id", _tenantGuid.ToString()));
        ClaimsPrincipal principal = new(identity);
        _context.User.Returns(principal);
        _context.ConnectionId.Returns($"conn-{userId}");
    }

    private void SetupUserWithSubClaim(string userId)
    {
        ClaimsIdentity identity = new("test");
        identity.AddClaim(new Claim("sub", userId));
        ClaimsPrincipal principal = new(identity);
        _context.User.Returns(principal);
        _context.ConnectionId.Returns($"conn-{userId}");
    }

    private void SetupAuthenticatedStaffUser(string userId, string role)
    {
        ClaimsIdentity identity = new("test");
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId));
        identity.AddClaim(new Claim("org_id", _tenantGuid.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Role, role));
        ClaimsPrincipal principal = new(identity);
        _context.User.Returns(principal);
        _context.ConnectionId.Returns($"conn-{userId}");
    }

    private void SetupUnauthenticatedUser()
    {
        _context.User.Returns((ClaimsPrincipal?)null);
        _context.ConnectionId.Returns("conn-anon");
    }

    [Fact]
    public async Task OnConnectedAsync_WithAuthenticatedUser_TracksConnectionAndSendsPresence()
    {
        SetupAuthenticatedUser("user-1");

        await _hub.OnConnectedAsync();

        await _presenceService.Received(1).TrackConnectionAsync(_tenantGuid, "user-1", "conn-user-1", TestContext.Current.CancellationToken);
        string expectedGroup = $"tenant:{_tenantGuid}";
        await _dispatcher.Received(1).SendToGroupAsync(
            expectedGroup,
            Arg.Is<RealtimeEnvelope>(e => e.Module == "Presence" && e.Type == "UserOnline"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnConnectedAsync_WithSubClaim_TracksConnectionCorrectly()
    {
        SetupUserWithSubClaim("user-sub");

        await _hub.OnConnectedAsync();

        await _presenceService.Received(1).TrackConnectionAsync(_tenantGuid, "user-sub", "conn-user-sub", TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OnConnectedAsync_WithNullUser_AbortsConnection()
    {
        SetupUnauthenticatedUser();

        await _hub.OnConnectedAsync();

        _context.Received(1).Abort();
        await _presenceService.DidNotReceive().TrackConnectionAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), TestContext.Current.CancellationToken);
        await _dispatcher.DidNotReceive().SendToGroupAsync(Arg.Any<string>(), Arg.Any<RealtimeEnvelope>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnConnectedAsync_WithNoUserIdClaims_AbortsConnection()
    {
        ClaimsIdentity identity = new("test");
        identity.AddClaim(new Claim(ClaimTypes.Email, "test@example.com"));
        ClaimsPrincipal principal = new(identity);
        _context.User.Returns(principal);
        _context.ConnectionId.Returns("conn-no-id");

        await _hub.OnConnectedAsync();

        _context.Received(1).Abort();
    }

    [Fact]
    public async Task OnDisconnectedAsync_UserGoesOffline_SendsOfflinePresence()
    {
        string connectionId = "conn-1";
        _context.ConnectionId.Returns(connectionId);
        _presenceService.GetUserIdByConnectionAsync(connectionId, Arg.Any<CancellationToken>())
            .Returns("user-1");
        _presenceService.IsUserOnlineAsync(_tenantGuid, "user-1", Arg.Any<CancellationToken>())
            .Returns(false);

        await _hub.OnDisconnectedAsync(null);

        await _presenceService.Received(1).RemoveConnectionAsync(connectionId, Arg.Any<CancellationToken>());
        string expectedGroup = $"tenant:{_tenantGuid}";
        await _dispatcher.Received(1).SendToGroupAsync(
            expectedGroup,
            Arg.Is<RealtimeEnvelope>(e => e.Module == "Presence" && e.Type == "UserOffline"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnDisconnectedAsync_UserStillOnline_DoesNotSendOfflinePresence()
    {
        string connectionId = "conn-1";
        _context.ConnectionId.Returns(connectionId);
        _presenceService.GetUserIdByConnectionAsync(connectionId, Arg.Any<CancellationToken>())
            .Returns("user-1");
        _presenceService.IsUserOnlineAsync(_tenantGuid, "user-1", Arg.Any<CancellationToken>())
            .Returns(true);

        await _hub.OnDisconnectedAsync(null);

        await _presenceService.Received(1).RemoveConnectionAsync(connectionId, Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().SendToGroupAsync(
            Arg.Any<string>(),
            Arg.Is<RealtimeEnvelope>(e => e.Type == "UserOffline"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnDisconnectedAsync_UnknownConnection_DoesNotSendPresence()
    {
        string connectionId = "conn-unknown";
        _context.ConnectionId.Returns(connectionId);
        _presenceService.GetUserIdByConnectionAsync(connectionId, Arg.Any<CancellationToken>())
            .Returns((string?)null);

        await _hub.OnDisconnectedAsync(null);

        await _presenceService.Received(1).RemoveConnectionAsync(connectionId, Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().SendToGroupAsync(Arg.Any<string>(), Arg.Any<RealtimeEnvelope>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnDisconnectedAsync_WithException_StillCleansUp()
    {
        string connectionId = "conn-err";
        _context.ConnectionId.Returns(connectionId);
        _presenceService.GetUserIdByConnectionAsync(connectionId, Arg.Any<CancellationToken>())
            .Returns("user-err");
        _presenceService.IsUserOnlineAsync(_tenantGuid, "user-err", Arg.Any<CancellationToken>())
            .Returns(false);

        await _hub.OnDisconnectedAsync(new InvalidOperationException("test error"));

        await _presenceService.Received(1).RemoveConnectionAsync(connectionId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JoinGroup_AddsConnectionToGroup()
    {
        _context.ConnectionId.Returns("conn-1");
        string groupId = $"tenant:{_tenantGuid}:resource:123";

        await _hub.JoinGroup(groupId);

        await _groups.Received(1).AddToGroupAsync("conn-1", groupId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LeaveGroup_RemovesConnectionFromGroup()
    {
        _context.ConnectionId.Returns("conn-1");
        string groupId = $"tenant:{_tenantGuid}:resource:456";

        await _hub.LeaveGroup(groupId);

        await _groups.Received(1).RemoveFromGroupAsync("conn-1", groupId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JoinGroup_WithMatchingTenant_AddsToGroup()
    {
        _context.ConnectionId.Returns("conn-1");
        string groupId = $"tenant:{_tenantGuid}:resource:123";

        await _hub.JoinGroup(groupId);

        await _groups.Received(1).AddToGroupAsync("conn-1", groupId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JoinGroup_WithDifferentTenant_ThrowsHubException()
    {
        _context.ConnectionId.Returns("conn-1");
        Guid otherTenantId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        string groupId = $"tenant:{otherTenantId}:resource:123";

        Func<Task> act = () => _hub.JoinGroup(groupId);

        await act.Should().ThrowAsync<HubException>().WithMessage("*tenant mismatch*");
    }

    [Fact]
    public async Task LeaveGroup_WithDifferentTenant_ThrowsHubException()
    {
        _context.ConnectionId.Returns("conn-1");
        Guid otherTenantId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        string groupId = $"tenant:{otherTenantId}:resource:456";

        Func<Task> act = () => _hub.LeaveGroup(groupId);

        await act.Should().ThrowAsync<HubException>().WithMessage("*tenant mismatch*");
    }

    [Fact]
    public async Task JoinGroup_WithNonTenantPrefix_AllowsJoin()
    {
        _context.ConnectionId.Returns("conn-1");
        string groupId = "page:/dashboard";

        await _hub.JoinGroup(groupId);

        await _groups.Received(1).AddToGroupAsync("conn-1", groupId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JoinGroup_WithMalformedTenantGroup_ThrowsHubException()
    {
        _context.ConnectionId.Returns("conn-1");
        string groupId = "tenant:not-a-guid";

        Func<Task> act = () => _hub.JoinGroup(groupId);

        await act.Should().ThrowAsync<HubException>().WithMessage("*Invalid tenant group format*");
    }

    [Fact]
    public async Task UpdatePageContext_WithAuthenticatedUser_SetsContextAndSendsViewers()
    {
        SetupAuthenticatedUser("user-1");
        string pageGroup = $"page:{_tenantGuid}:/dashboard";
        IClientProxy groupProxy = Substitute.For<IClientProxy>();
        _clients.Group(pageGroup).Returns(groupProxy);

        List<UserPresence> viewers = [new UserPresence("user-1", null, ["conn-user-1"], ["/dashboard"])];
        _presenceService.GetUsersOnPageAsync(_tenantGuid, "/dashboard", Arg.Any<CancellationToken>())
            .Returns(viewers);

        await _hub.UpdatePageContext("/dashboard");

        await _presenceService.Received(1).SetPageContextAsync(_tenantGuid, "conn-user-1", "/dashboard", Arg.Any<CancellationToken>());
        await _groups.Received(1).AddToGroupAsync("conn-user-1", pageGroup, Arg.Any<CancellationToken>());
        await groupProxy.Received(1).SendCoreAsync(
            "ReceivePresence",
            Arg.Is<object?[]>(args => args.Length == 1 && MatchesEnvelopeType(args[0], "PageViewersUpdated")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdatePageContext_WithNullUser_ReturnsEarly()
    {
        SetupUnauthenticatedUser();

        await _hub.UpdatePageContext("/dashboard");

        await _presenceService.DidNotReceive().SetPageContextAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnConnectedAsync_AdminUser_JoinsStaffGroup()
    {
        SetupAuthenticatedStaffUser("admin-1", "admin");

        await _hub.OnConnectedAsync();

        string staffGroup = $"tenant:{_tenantGuid}:staff";
        await _groups.Received(1).AddToGroupAsync("conn-admin-1", staffGroup, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnConnectedAsync_ManagerUser_JoinsStaffGroup()
    {
        SetupAuthenticatedStaffUser("manager-1", "manager");

        await _hub.OnConnectedAsync();

        string staffGroup = $"tenant:{_tenantGuid}:staff";
        await _groups.Received(1).AddToGroupAsync("conn-manager-1", staffGroup, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnConnectedAsync_RegularUser_DoesNotJoinStaffGroup()
    {
        SetupAuthenticatedUser("user-1");

        await _hub.OnConnectedAsync();

        string staffGroup = $"tenant:{_tenantGuid}:staff";
        await _groups.DidNotReceive().AddToGroupAsync("conn-user-1", staffGroup, Arg.Any<CancellationToken>());
    }

    public void Dispose()
    {
        _hub.Dispose();
    }

    private static bool MatchesEnvelopeType(object? obj, string type)
        => obj is RealtimeEnvelope e && e.Type == type;
}
