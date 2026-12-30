using Microsoft.Extensions.Configuration;
using OpenTelemetry.Exporter;
using Wallow.ServiceDefaults;

namespace Wallow.Api.Tests;

public sealed class TelemetryConfigurationTests
{
    [Fact]
    public void DisabledAndControlOnlyHostsHaveNoDestination()
    {
        using ConfigurationManager config = new() { ["Telemetry:ControlEndpoint"] = "https://control" };
        TelemetryOptions.Resolve(config).Enabled.Should().BeFalse();
        config["OTEL_EXPORTER_OTLP_ENDPOINT"] = "INVALID";
        config["Telemetry:Export:Credential"] = "PRIVATE.secret";
        config["OTEL_SDK_DISABLED"] = "true";
        TelemetryOptions.Resolve(config).Mode.Should().Be("disabled");
    }

    [Theory]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT", "https://PRIVATE:password@server")]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT", "https://server/v1/logs")]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT", "http://public.example.org")]
    [InlineData("OTEL_EXPORTER_OTLP_METRICS_ENDPOINT", "https://another/v1/metrics")]
    [InlineData("OTEL_EXPORTER_OTLP_TRACES_PROTOCOL", "grpc")]
    [InlineData("OTEL_EXPORTER_OTLP_PROTOCOL", "http/json")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS", "Authorization=PRIVATE%0d%0a")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS", "Cookie=PRIVATE")]
    [InlineData("OTEL_EXPORTER_OTLP_LOGS_HEADERS", "X-Credential=PRIVATE")]
    [InlineData("OTEL_TRACES_SAMPLER_ARG", "NaN")]
    [InlineData("OTEL_TRACES_SAMPLER_ARG", "-1")]
    [InlineData("OTEL_TRACES_SAMPLER_ARG", "1.01")]
    [InlineData("Telemetry:Export:Credential", "PRIVATE.key")]
    public void PreflightRejectsInvalidOrConflictingDestinationsWithoutSecretDisclosure(string key, string value)
    {
        using ConfigurationManager config = new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://server" };
        config[key] = value;
        Action resolve = () => TelemetryOptions.Resolve(config);
        resolve.Should().Throw<InvalidOperationException>().Which.ToString().Should().NotContain("PRIVATE");
        TelemetryOptions.ForHost(config, "Production").Enabled.Should().BeFalse();
    }

    [Fact]
    public void DirectHeadersAndPartialSignalSelectionAreExplicit()
    {
        using ConfigurationManager config = new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://central.example.org/otel/",
            ["OTEL_EXPORTER_OTLP_HEADERS"] = "Authorization=Bearer%20PRIVATE",
            ["OTEL_TRACES_EXPORTER"] = "none",
            ["OTEL_METRICS_EXPORTER"] = "none",
            ["OTEL_SERVICE_NAME"] = "fork-api",
            ["OTEL_RESOURCE_ATTRIBUTES"] = "service.version=v2,service.namespace=fork,deployment.environment.name=staging,user.name=PRIVATE",
        };
        TelemetryOptions settings = TelemetryOptions.Resolve(config);
        settings.Destination("logs").Should().Be(new Uri("https://central.example.org/otel/v1/logs"));
        settings.Destination("traces").Should().BeNull();
        settings.Destination("metrics").Should().BeNull();
        settings.Headers["Authorization"].Should().Be("Bearer PRIVATE");
        settings.Summary.Should().Contain("fork-api").And.Contain("staging").And.Contain("v2").And.NotContain("PRIVATE");
        settings.Instance.Should().NotBe(TelemetryOptions.Resolve(config).Instance);
    }

    [Fact]
    public void AspireSupportsExplicitGrpcAndServerAuthentication()
    {
        using ConfigurationManager config = new()
        {
            ["ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL"] = "https://localhost:5001",
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://localhost:4317",
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "grpc",
            ["OTEL_EXPORTER_OTLP_HEADERS"] = "x-otlp-api-key=PRIVATE",
        };
        TelemetryOptions settings = TelemetryOptions.Resolve(config);
        settings.Protocol.Should().Be(OtlpExportProtocol.Grpc);
        settings.Destination("logs").Should().Be(new Uri("https://localhost:4317"));
        settings.Mode.Should().Be("aspire");
        settings.Summary.Should().NotContain("PRIVATE");
    }

    [Fact]
    public void MountedSecretMapIsReadOnceAndValidatedBeforeEnablingAnyExporter()
    {
        string path = Path.GetTempFileName();
        try
        {
            using ConfigurationManager config = new()
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://central.example.org",
                ["WALLOW_OTLP_HEADERS_FILE"] = path,
            };
            File.WriteAllText(path, """{"Authorization":"Bearer PRIVATE"}""");
            TelemetryOptions settings = TelemetryOptions.Resolve(config);
            settings.Headers["Authorization"].Should().Be("Bearer PRIVATE");
            settings.Summary.Should().NotContain("PRIVATE").And.NotContain(path);
            foreach (string invalid in new[]
            {
                """{"X-Token":"PRIVATE","x-token":"PRIVATE"}""",
                """{"Host":"PRIVATE"}""",
                """{"X-Token":"PRIVATE\n"}""",
                """{"X-Token":null}""",
                new string('x', (16 * 1024) + 1),
            })
            {
                File.WriteAllText(path, invalid);
                Action resolve = () => TelemetryOptions.Resolve(config);
                resolve.Should().Throw<InvalidOperationException>().Which.ToString().Should().NotContain("PRIVATE");
            }
        }
        finally { File.Delete(path); }
    }
}
