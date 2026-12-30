using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;
using Wallow.ServiceDefaults;

namespace Wallow.Architecture.Tests;

public class TraceSamplerConfigurationTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    public async Task SdkHonorsLocalRootRatioAndBothTrustedParentDecisions(string? ratio, bool recorded)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Configuration["OTEL_TRACES_SAMPLER_ARG"] = ratio;
        builder.Configuration["OTEL_SDK_DISABLED"] = "false";
        builder.Configuration["Logging:NamespacePrefix"] = "SamplerProbe";
        builder.AddServiceDefaults();
        await using WebApplication app = builder.Build();
        _ = app.Services.GetRequiredService<TracerProvider>();
        using ActivitySource source = new("SamplerProbe");
        using Activity? root = source.StartActivity("probe", ActivityKind.Internal, default(ActivityContext));
        (root?.Recorded ?? false).Should().Be(recorded);

        foreach (bool upstream in new[] { false, true })
        {
            ActivityContext parent = new(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(),
                upstream ? ActivityTraceFlags.Recorded : ActivityTraceFlags.None, isRemote: true);
            using Activity? child = source.StartActivity("child", ActivityKind.Server, parent);
            child!.TraceId.Should().Be(parent.TraceId);
            child.Recorded.Should().Be(upstream);
        }
    }
}
