using System.Diagnostics;
using System.Text.RegularExpressions;
using Wallow.Shared.Kernel;
using Wallow.Shared.Kernel.Domain;
using Wolverine;

namespace Wallow.Shared.Infrastructure.Core.Middleware;

// A middleware return value belongs to one invocation, including each retry or fan-out.
public sealed class MessageDeliveryTiming
{
    internal long Started { get; } = Stopwatch.GetTimestamp();
    internal bool Reported { get; set; }
}

public static partial class WolverineModuleTaggingMiddleware
{
    // Wolverine creates the native span and transports its W3C parent in Envelope.ParentId.
    public static MessageDeliveryTiming Before(Envelope envelope)
    {
        MessageDeliveryTiming delivery = new();
        if (envelope.Message is not { } message) { return delivery; }

        Type messageType = message.GetType();
        if (messageType.Name.Length <= 128)
        {
            Activity.Current?.SetTag("message_type", messageType.Name);
        }
        string module = ResolveModule(messageType);
        if (module != "unknown")
        {
            Activity.Current?.SetTag("wallow.module", module);
        }

        if (message is IDomainEvent)
        {
            Diagnostics.DomainEventsPublishedTotal.Add(1,
                new KeyValuePair<string, object?>("event_type", messageType.Name));
        }
        return delivery;
    }

    public static void After(Envelope envelope, MessageDeliveryTiming delivery) => RecordMetrics(envelope, delivery, "success");

    // Finally runs even on failed deliveries. Do not intercept exceptions or alter retry policy.
    public static void Finally(Envelope envelope, MessageDeliveryTiming delivery) => RecordMetrics(envelope, delivery, "failure");

    private static void RecordMetrics(Envelope envelope, MessageDeliveryTiming delivery, string status)
    {
        if (envelope.Message is null || delivery.Reported) { return; }
        delivery.Reported = true;
        Type messageType = envelope.Message.GetType();
        string module = ResolveModule(messageType);

        KeyValuePair<string, object?>[] tags =
        [
            new("message_type", messageType.Name),
            new("module", module),
            new("status", status)
        ];

        Diagnostics.MessagesTotal.Add(1, tags);

        Diagnostics.MessageDuration.Record(Stopwatch.GetElapsedTime(delivery.Started).TotalMilliseconds, tags);
    }

    private static string ResolveModule(Type messageType)
    {
        string? ns = messageType.Namespace;
        if (ns is null)
        {
            return "unknown";
        }

        Match match = ModuleNamePattern().Match(ns);
        return match.Success ? match.Groups["module"].Value : "unknown";
    }

    [GeneratedRegex(@"^Wallow\.(?:Shared\.Contracts\.(?<module>\w+)\.Events|(?<module>\w+)\.(?:Application|Infrastructure))\b", RegexOptions.NonBacktracking)]
    private static partial Regex ModuleNamePattern();
}
