using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime.Serialization;

namespace Wallow.Shared.Infrastructure.Tests.Messaging;

public sealed class ProtectedMessageStorageTests
{
    private const string Marker = "synthetic-recipient@example.org";
    private sealed record Example(string Recipient, string Body);

    [Fact]
    public async Task EnvelopeBodyStaysProtectedAcrossReadRetryAndDeadLetter()
    {
        ServiceCollection services = new();
        services.AddProtectedMessageStorage();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        await using ServiceProvider host = services.BuildServiceProvider();
#pragma warning disable CA2000 // Options are configured without starting a Wolverine runtime.
        WolverineOptions options = new();
#pragma warning restore CA2000
        Example original = new(Marker, "https://example.org/invite?token=synthetic-secret");
        IMessageSerializer previous = options.DefaultSerializer;
        byte[] old = previous.WriteMessage(original);
        Encoding.UTF8.GetString(old).Should().Contain(Marker);
        host.GetRequiredService<IWolverineExtension>().Configure(options);

        Envelope legacy = new() { ContentType = previous.ContentType, Data = old };
        options.DetermineSerializer(legacy).ReadFromData(typeof(Example), legacy).Should().Be(original);
        IMessageSerializer writer = options.DefaultSerializer;
        Envelope outgoing = new(original) { ContentType = writer.ContentType, Serializer = writer };
        Envelope incoming = new() { ContentType = outgoing.ContentType, Data = outgoing.Data };
        IMessageSerializer reader = options.DetermineSerializer(incoming);
        reader.ReadFromData(typeof(Example), incoming).Should().Be(original);
        string stored = Encoding.UTF8.GetString(incoming.Body.Span);
        stored.Should().NotContain(Marker).And.NotContain("synthetic-secret").And.NotContain("https://");
        Action wrongType = () => reader.ReadFromData(typeof(string), incoming);
        wrongType.Should().Throw<CryptographicException>();

        IDeadLetterInterceptor interceptor = host.GetRequiredService<IDeadLetterInterceptor>();
        Exception? failure = await interceptor.BeforeStoreAsync(outgoing, new InvalidOperationException(Marker),
            TestContext.Current.CancellationToken);
        failure.Should().NotBeNull();
        failure!.ToString().Should().NotContain(Marker);
        Encoding.UTF8.GetString(outgoing.Body.Span).Should().Be(stored);

        legacy.Message = original;
        await interceptor.BeforeStoreAsync(legacy, new InvalidOperationException(Marker), TestContext.Current.CancellationToken);
        legacy.ContentType.Should().Be(writer.ContentType);
        Encoding.UTF8.GetString(legacy.Body.Span).Should().NotContain(Marker);
        options.DetermineSerializer(legacy).ReadFromData(typeof(Example), legacy).Should().Be(original);
    }
}
