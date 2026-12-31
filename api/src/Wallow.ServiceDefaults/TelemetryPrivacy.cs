using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;

namespace Wallow.ServiceDefaults;

/// <summary>Allow known dimensions at creation. Unknown text and arbitrary objects never enter an export queue.</summary>
internal static partial class TelemetryPrivacy
{
    public static bool IsLabel(string value) => Label().IsMatch(value);

    public static string Name(string? value, string fallback) => value is not null && Identifier().IsMatch(value) ? value : fallback;

    private static object? Attribute(string key, object? value) => (key, value) switch
    {
        ("http.route", string route) when Route().IsMatch(route) => route,
        ("http.request.method" or "RequestMethod", "GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD" or "OPTIONS" or "TRACE" or "CONNECT" or "_OTHER") => value,
        ("url.scheme", "https" or "http") => value,
        ("http.response.status_code" or "StatusCode" or "Attempt" or "attempt" or "Count" or "count" or "messaging.batch.message_count", int or long) => value,
        ("Elapsed", double time) when double.IsFinite(time) => time,
        ("outcome", "accepted" or "rejected" or "failed" or "cancelled" or "success" or "failure") => value,
        ("error.type" or "db.system" or "db.system.name" or "db.operation.name" or "messaging.system" or "messaging.operation.type"
            or "wallow.module" or "Module" or "event_type" or "message_type" or "FailureType", string text) when IsLabel(text) => text,
        _ => null,
    };

    public static bool Prepare(Activity activity)
    {
        if (!activity.Recorded) { return false; }
        activity.TraceStateString = null;
        activity.SetStatus(activity.Status);
        // The receive span precedes handler middleware. Wolverine supplies its qualified
        // message type. Keep only the bounded type name used on the handler span.
        if (activity.Source.Name == "Wolverine" && activity.GetTagItem("message_type") is null
            && activity.GetTagItem("messaging.message_type") is string { Length: <= 256 } qualified)
        {
            activity.SetTag("message_type", Name(qualified[(qualified.AsSpan().LastIndexOf('.') + 1)..], "unknown"));
        }
        // Remove unsafe tags even when the source was framework or dependency instrumentation.
        HashSet<string> keys = new(StringComparer.Ordinal);
        int count = 0;
        foreach ((string key, object? value) in activity.TagObjects.Take(65).ToArray())
        {
            if (++count > 64 || !keys.Add(key)) { return false; }
            activity.SetTag(key, count > 32 ? null : Attribute(key, value));
        }

        activity.DisplayName = activity.Source.Name switch
        {
            "Npgsql" => "db.query",
            _ when activity.Source.Name.StartsWith("Wolverine", StringComparison.Ordinal) => "messaging.process",
            _ when activity.Kind is ActivityKind.Server or ActivityKind.Client =>
                activity.GetTagItem("http.route") is string route ? $"{activity.GetTagItem("http.request.method") ?? "HTTP"} {route}" : "http.request",
            _ => Name(activity.DisplayName, "application.operation"),
        };

        // Activity events and links are immutable. Reject an unsafe record before it can enter
        // the SDK queue, including detached links and exception events carrying free text.
        int events = 0;
        foreach (ActivityEvent item in activity.Events)
        {
            if (++events > 8 || Name(item.Name, "").Length == 0 || !SafeTags(item.Tags)) { return false; }
        }
        int links = 0;
        foreach (ActivityLink link in activity.Links)
        {
            if (++links > 8 || !string.IsNullOrEmpty(link.Context.TraceState) || !SafeTags(link.Tags)) { return false; }
        }
        return activity.Source.Name.Length <= 128 && activity.Source.Version?.Length is not > 128;
    }

    private static bool SafeTags(IEnumerable<KeyValuePair<string, object?>>? values)
    {
        if (values is null) { return true; }
        int count = 0;
        foreach ((string key, object? value) in values)
        {
            if (++count > 2 || Attribute(key, value) is null || value is string { Length: > 64 }) { return false; }
        }
        return true;
    }

    public static bool Prepare(LogRecord log, ConditionalWeakTable<Exception, object> exceptions)
    {
        Exception? error = log.Exception;
        if (error is not null && log.CategoryName == "Serilog.AspNetCore.RequestLoggingMiddleware") { return false; }
        if (error is not null && !exceptions.TryAdd(error, new object())) { return false; }

        string name = error is not null
            ? log.LogLevel >= LogLevel.Error ? "exception.unexpected" : "application.failure.handled"
            : Name(log.EventId.Name, "application.log");
        Dictionary<string, object?> safe = new(StringComparer.Ordinal);
        foreach ((string key, object? value) in log.Attributes?.Take(28) ?? [])
        {
            if (Attribute(key, value) is { } field) { safe[key] = field; }
        }
        if (error is not null)
        {
            safe["exception.type"] = Name(error.GetType().Name, "Error");
            safe["exception.stacktrace"] = string.Join('\n', new StackTrace(error, false).GetFrames().Take(6)
                .Select(frame => Name(frame.GetMethod()?.Name, "unknown")));
        }
        log.EventId = new EventId(log.EventId.Id, name);
        log.CategoryName = Name(log.CategoryName, "application");
        log.Body = name;
        log.FormattedMessage = null;
        log.TraceState = null;
        log.Exception = null;
        log.Attributes = safe.ToArray();
        return true;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Label();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_.-]{0,127}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Identifier();

    [GeneratedRegex(@"\A/?[a-zA-Z0-9._/{}:*()=-]{0,255}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Route();
}
