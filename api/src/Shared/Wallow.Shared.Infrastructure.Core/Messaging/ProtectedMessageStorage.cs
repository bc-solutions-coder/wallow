using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime.Serialization;

namespace Wallow.Shared.Infrastructure.Core.Messaging;

public static class ProtectedMessageStorage
{
    /// <summary>Protect local JSON bodies before the outbox, inbox or dead-letter store sees them.</summary>
    public static IServiceCollection AddProtectedMessageStorage(this IServiceCollection services)
    {
        services.AddDataProtection();
        services.AddWolverineExtension<ProtectedJsonExtension>();
        services.AddSingleton<IDeadLetterInterceptor, RedactDeadLetter>();
        return services;
    }

    private sealed class ProtectedJsonExtension(IDataProtectionProvider keys) : IWolverineExtension
    {
        public void Configure(WolverineOptions options)
        {
            // Wolverine retains the old JSON reader by content type. Install this on the host
            // so even producers without a Notifications dependency use the same wire format.
            options.DefaultSerializer = new ProtectedJson(options.DefaultSerializer, keys);
        }
    }

    private sealed class ProtectedJson(IMessageSerializer json, IDataProtectionProvider keys) : IMessageSerializer
    {
        public string ContentType => "application/vnd.wallow.protected-json";

        public byte[] Write(Envelope envelope) => WriteMessage(envelope.Message!);

        public byte[] WriteMessage(object message)
        {
            byte[] plaintext = json.WriteMessage(message);
            try
            {
                return Protector(message.GetType()).Protect(plaintext);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }

        public object ReadFromData(Type messageType, Envelope envelope)
        {
            // Keep the original envelope encrypted through handler failures and retries.
            byte[] plaintext = Protector(messageType).Unprotect(envelope.Body.ToArray());
            try
            {
                return json.ReadFromData(messageType, new Envelope { Data = plaintext });
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }

        public object ReadFromData(byte[]? data) => throw new NotSupportedException("A message type is required.");

        private IDataProtector Protector(Type type) =>
            keys.CreateProtector("Wallow.Wolverine.Json.v1", type.FullName ?? type.Name);
    }

    private sealed class RedactDeadLetter(IDataProtectionProvider keys) : IDeadLetterInterceptor
    {
        private readonly ProtectedJson _legacyWriter = new(new SystemTextJsonSerializer(SystemTextJsonSerializer.DefaultOptions()), keys);

        public ValueTask<Exception?> BeforeStoreAsync(Envelope envelope, Exception? exception, CancellationToken cancellation)
        {
            // A failure while draining legacy JSON should not create another plaintext copy.
            if (envelope.ContentType == "application/json" && envelope.Message is not null)
            {
                envelope.Data = _legacyWriter.Write(envelope);
                envelope.Serializer = _legacyWriter;
                envelope.ContentType = _legacyWriter.ContentType;
            }
            // The exception is written outside the serializer, including in envelope headers.
            return ValueTask.FromResult<Exception?>(exception is null
                ? null
                : new InvalidOperationException("Message handling failed. Inspect the message ID and failure group."));
        }
    }
}
