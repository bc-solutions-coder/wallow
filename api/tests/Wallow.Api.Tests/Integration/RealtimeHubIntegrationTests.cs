using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Integration;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class RealtimeHubIntegrationTests
{
    private readonly WallowApiFactory _factory;

    public RealtimeHubIntegrationTests(WallowApiFactory factory)
    {
        _factory = factory;
        _ = _factory.Server;
    }

    [Fact]
    public async Task AuthenticatedClient_CanConnect()
    {
        await using HubConnection connection = CreateHubConnection("user-1");

        await connection.StartAsync(TestContext.Current.CancellationToken);

        connection.State.Should().Be(HubConnectionState.Connected);

        await connection.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task UnauthenticatedClient_IsRejected()
    {
        await using HubConnection connection = new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/realtime", options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            })
            .Build();

        // Accept a failed start or a disconnected state for this unauthenticated client.
        try
        {
            await connection.StartAsync(TestContext.Current.CancellationToken);

            connection.State.Should().NotBe(HubConnectionState.Connected,
                "unauthenticated clients should not be able to connect");
        }
        catch (HttpRequestException)
        {
            // Failed startup is an accepted outcome here.
        }
        catch (InvalidOperationException)
        {
            // Failed startup is an accepted outcome here.
        }
    }

    [Fact]
    public async Task Client_ReceivesNotification()
    {
        const string userId = "user-notif";
        await using HubConnection connection = CreateHubConnection(userId);
        TaskCompletionSource<RealtimeEnvelope> tcs = new();

        connection.On<RealtimeEnvelope>("ReceiveNotifications", envelope => tcs.TrySetResult(envelope));
        await connection.StartAsync(TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken); // Allow LongPolling cycle to establish

        IRealtimeDispatcher dispatcher = _factory.Services.GetRequiredService<IRealtimeDispatcher>();
        await dispatcher.SendToUserAsync(userId, RealtimeEnvelope.Create("Notifications", "TaskAssigned", new { TaskId = 42 }), TestContext.Current.CancellationToken);

        RealtimeEnvelope received = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        received.Module.Should().Be("Notifications");
        received.Type.Should().Be("TaskAssigned");

        await connection.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Client_JoinsGroup_ReceivesGroupMessages()
    {
        await using HubConnection connection = CreateHubConnection("user-group");
        TaskCompletionSource<RealtimeEnvelope> tcs = new();

        connection.On<RealtimeEnvelope>("ReceiveBilling", envelope => tcs.TrySetResult(envelope));
        await connection.StartAsync(TestContext.Current.CancellationToken);
        string tenantGroup = $"tenant:{TestConstants.TestTenantId}";
        await connection.InvokeAsync("JoinGroup", tenantGroup, cancellationToken: TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken); // Allow LongPolling cycle to establish

        IRealtimeDispatcher dispatcher = _factory.Services.GetRequiredService<IRealtimeDispatcher>();
        await dispatcher.SendToGroupAsync(tenantGroup, RealtimeEnvelope.Create("Billing", "InvoiceCreated", new { TaskId = 7 }), TestContext.Current.CancellationToken);

        RealtimeEnvelope received = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        received.Module.Should().Be("Billing");
        received.Type.Should().Be("InvoiceCreated");

        await connection.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Client_UpdatesPageContext_OthersNotified()
    {
        await using HubConnection conn1 = CreateHubConnection("user-page-1");
        await using HubConnection conn2 = CreateHubConnection("user-page-2");

        TaskCompletionSource<RealtimeEnvelope> tcs1 = new();
        TaskCompletionSource<RealtimeEnvelope> tcs2 = new();

        conn1.On<RealtimeEnvelope>("ReceivePresence", e =>
        {
            if (e.Type == "PageViewersUpdated")
            {
                tcs1.TrySetResult(e);
            }
        });
        conn2.On<RealtimeEnvelope>("ReceivePresence", e =>
        {
            if (e.Type == "PageViewersUpdated")
            {
                tcs2.TrySetResult(e);
            }
        });

        await conn1.StartAsync(TestContext.Current.CancellationToken);
        await conn2.StartAsync(TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken); // Allow LongPolling cycle to establish

        await conn1.InvokeAsync("UpdatePageContext", "/dashboard", cancellationToken: TestContext.Current.CancellationToken);
        await conn2.InvokeAsync("UpdatePageContext", "/dashboard", cancellationToken: TestContext.Current.CancellationToken);

        RealtimeEnvelope envelope1 = await tcs1.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        RealtimeEnvelope envelope2 = await tcs2.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        envelope1.Type.Should().Be("PageViewersUpdated");
        envelope2.Type.Should().Be("PageViewersUpdated");

        await conn1.StopAsync(TestContext.Current.CancellationToken);
        await conn2.StopAsync(TestContext.Current.CancellationToken);
    }

    private HubConnection CreateHubConnection(string userId)
    {
        string token = JwtTokenHelper.GenerateToken(userId);

        return new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/realtime", options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            })
            .Build();
    }
}
