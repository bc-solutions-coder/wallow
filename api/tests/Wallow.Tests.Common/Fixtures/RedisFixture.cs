using Testcontainers.Redis;

namespace Wallow.Tests.Common.Fixtures;

public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer _redis = new RedisBuilder("valkey/valkey:8-alpine")
        .WithCleanUp(true)
        .Build();

    public string ConnectionString => _redis.GetConnectionString();

    public async ValueTask InitializeAsync() => await _redis.StartAsync();


    public async ValueTask DisposeAsync() => await _redis.DisposeAsync();
}
