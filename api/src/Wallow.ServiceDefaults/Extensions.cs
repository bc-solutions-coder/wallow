using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Wallow.ServiceDefaults;

public static class Extensions
{
    private static readonly double[] _httpBuckets = [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2, 2.5, 5, 7.5, 10];
    private static readonly string[] _httpTags = ["http.request.method", "http.route", "http.response.status_code", "url.scheme", "error.type"];
    private static readonly string[] _moduleTags = ["check_name", "outcome", "module", "message_type", "event_type", "status", "cache_key_prefix", "channel", "operation", "result"];

    public static IHostApplicationBuilder AddServiceDefaults(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        TelemetryOptions settings = TelemetryOptions.ForHost(builder.Configuration, builder.Environment.EnvironmentName);
        builder.Services.AddSingleton(settings);
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddServiceDiscovery();
            http.AddStandardResilienceHandler();
            http.ConfigurePrimaryHttpMessageHandler((handler, _) =>
            {
                if (handler is SocketsHttpHandler sockets)
                {
                    sockets.ActivityHeadersPropagator = new OwnedHttpPropagator(settings);
                }
            });
        });
        builder.Services.AddHealthChecks();
        if (builder is WebApplicationBuilder) { builder.Services.AddSingleton<IHttpContextFactory, TelemetryContextFactory>(); }
        ConfigureOpenTelemetry(builder, settings);
        return builder;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapGet("/alive", () => Results.Ok("Alive")).AllowAnonymous().ExcludeFromDescription();
        return app;
    }

    private static ResourceBuilder Resource(TelemetryOptions settings) => ResourceBuilder.CreateEmpty()
        .AddService(settings.Service, settings.Namespace, settings.Release, serviceInstanceId: settings.Instance)
        .AddAttributes([new("deployment.environment.name", settings.Environment)]);

    [SuppressMessage("Reliability", "CA2000", Justification = "The host owns the delivery lifetime via its singleton factory.")]
    private static void ConfigureOpenTelemetry(IHostApplicationBuilder builder, TelemetryOptions settings)
    {
        if (bool.TryParse(builder.Configuration["OTEL_SDK_DISABLED"], out bool disabled) && disabled) { return; }

        string prefix = builder.Configuration["Logging:NamespacePrefix"] ?? "Wallow";
        TelemetryDelivery delivery = new();
        builder.Services.AddSingleton(_ => delivery);
        OpenTelemetryBuilder sdk = builder.Services.AddOpenTelemetry();
        if (!settings.Enabled || settings.Destination("traces") is not null)
        {
            sdk.WithTracing(tracing =>
            {
                tracing.SetResourceBuilder(Resource(settings))
                    .SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(settings.Ratio)))
                    .AddAspNetCoreInstrumentation(options => options.Filter = context =>
                        !context.Request.Path.StartsWithSegments("/health") &&
                        !context.Request.Path.StartsWithSegments("/alive") &&
                        !context.Request.Path.StartsWithSegments("/faro") &&
                        !IsReceiver(context.Connection.LocalPort, settings))
                    .AddHttpClientInstrumentation(options => options.FilterHttpRequestMessage = request =>
                        request.RequestUri is Uri uri && !IsReceiver(uri.Port, settings))
                    .AddSource(prefix, $"{prefix}.*", "Wolverine", "Wolverine.*", "Wolverine:*", "Npgsql");
                if (settings.Enabled) { tracing.AddProcessor(delivery.Traces(settings)); }
            });
        }
        if (!settings.Enabled || settings.Destination("metrics") is not null)
        {
            sdk.WithMetrics(metrics =>
            {
                metrics.SetResourceBuilder(Resource(settings))
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddProcessInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter("Wallow.Notifications", prefix, $"{prefix}.*", "Wolverine:*", "Microsoft.AspNetCore.Hosting",
                        "Microsoft.AspNetCore.Server.Kestrel", "Microsoft.Extensions.Caching.Memory.MemoryCache")
                    .AddView(instrument => View(instrument, prefix));
                if (settings.Enabled) { metrics.AddReader(delivery.Metrics(settings)); }
            });
        }
        if (settings.Destination("logs") is not null)
        {
            builder.Logging.AddOpenTelemetry(options =>
            {
                options.SetResourceBuilder(Resource(settings));
                options.IncludeFormattedMessage = false;
                options.IncludeScopes = false;
                options.AddProcessor(delivery.Logs(settings));
            });
        }
        if (settings.Enabled)
        {
            builder.Services.AddHostedService(services => services.GetRequiredService<TelemetryDelivery>());
        }
    }

    private static bool IsReceiver(int port, TelemetryOptions settings) =>
        settings.Destination("traces") is { IsLoopback: true } endpoint && endpoint.Port == port;

    private static MetricStreamConfiguration View(Instrument instrument, string prefix)
    {
        if (instrument.Name is "http.server.request.duration" or "http.client.request.duration")
        {
            return new ExplicitBucketHistogramConfiguration
            {
                Boundaries = _httpBuckets,
                TagKeys = _httpTags,
                CardinalityLimit = 512,
            };
        }
        if (instrument.Meter.Name == "Wallow.Notifications")
        {
            return new MetricStreamConfiguration { TagKeys = ["channel", "route", "outcome"], CardinalityLimit = 1024 };
        }
        if (instrument.Meter.Name == prefix || instrument.Meter.Name.StartsWith(prefix + ".", StringComparison.Ordinal)
            || instrument.Meter.Name.StartsWith("Wolverine:", StringComparison.Ordinal))
        {
            return new MetricStreamConfiguration { TagKeys = _moduleTags, CardinalityLimit = 256 };
        }
        return new MetricStreamConfiguration
        {
            TagKeys = ["gc.heap.generation", "gc.heap.name", "gc.type", "cpu.mode", "network.protocol.version", "network.transport", "error.type"],
            CardinalityLimit = 64,
        };
    }
}
