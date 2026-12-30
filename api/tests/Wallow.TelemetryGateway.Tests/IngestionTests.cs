using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Google.Protobuf;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;

namespace Wallow.TelemetryGateway.Tests;

public sealed class IngestionTests
{
    [Fact]
    public async Task OnlyAcknowledgedCredentialsCanForwardAndDeletionRevokesThem()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "registry.db");
        WebApplicationBuilder collectorBuilder = WebApplication.CreateSlimBuilder();
        await using WebApplication collector = collectorBuilder.Build();
        collector.Urls.Add("http://127.0.0.1:0");
        collector.MapPost("/v1/logs", () => Results.NoContent());
        await collector.StartAsync(TestContext.Current.CancellationToken);
        await using WebApplication control = await GatewayControl.CreateAsync(database, "management-secret", TimeProvider.System);
        await control.StartAsync(TestContext.Current.CancellationToken);
        await using WebApplication ingress = GatewayIngress.Create(database, new Uri(collector.Urls.Single()), TimeProvider.System);
        await ingress.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient client = new() { BaseAddress = new Uri(ingress.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "credential-a.application-secret");
        using HttpResponseMessage unknown = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        using HttpClient management = new() { BaseAddress = new Uri(control.Urls.Single()) };
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "management-secret");
        DesiredRegistration desired = new(1, "client-a", "application-a", "browser-a", "server-a",
            ["test"], RegistrationState.Enabled,
            [new DesiredCredential("credential-a", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("application-secret"))))], null);
        string path = $"/control/v1/registrations/{Guid.NewGuid()}";
        using HttpResponseMessage provisioned = await management.PutAsJsonAsync(path, desired, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, provisioned.StatusCode);
        client.DefaultRequestHeaders.Add("X-Wallow-Environment", "test");
        using HttpResponseMessage accepted = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        using ByteArrayContent oversized = new(new byte[1024 * 1024 + 1]);
        oversized.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using HttpResponseMessage tooLarge = await client.PostAsync("/v1/logs", oversized, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "management-secret");
        using HttpResponseMessage managementIngress = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, managementIngress.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "credential-a.application-secret");
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "credential-a.application-secret");
        using HttpResponseMessage ingressControl = await management.PutAsJsonAsync(path, desired, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, ingressControl.StatusCode);
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "management-secret");

        using HttpResponseMessage deleted = await management.PutAsJsonAsync(path, desired with { Revision = 2, State = RegistrationState.Deleted, Credentials = [] }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        using HttpResponseMessage rejected = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }
    [Fact]
    public async Task RotationDeadlineSurvivesRetryAndExpiresWithoutWallow()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "registry.db");
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 9, 7, 12, 0, 0, TimeSpan.Zero));
        WebApplicationBuilder collectorBuilder = WebApplication.CreateSlimBuilder();
        await using WebApplication collector = collectorBuilder.Build();
        collector.Urls.Add("http://127.0.0.1:0");
        collector.MapPost("/v1/logs", () => Results.NoContent());
        await collector.StartAsync(TestContext.Current.CancellationToken);
        await using WebApplication control = await GatewayControl.CreateAsync(database, "management-secret", clock);
        await control.StartAsync(TestContext.Current.CancellationToken);
        await using WebApplication ingress = GatewayIngress.Create(database, new Uri(collector.Urls.Single()), clock);
        await ingress.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient management = new() { BaseAddress = new Uri(control.Urls.Single()) };
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "management-secret");
        string verifier = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("application-secret")));
        DesiredRegistration desired = new(1, "client-a", "application-a", "browser-a", "server-a",
            ["test"], RegistrationState.Enabled, [new DesiredCredential("old", verifier)], null);
        string path = $"/control/v1/registrations/{Guid.NewGuid()}";
        using HttpResponseMessage first = await management.PutAsJsonAsync(path, desired, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        DesiredRegistration rotation = desired with
        {
            Revision = 2,
            Credentials = [new DesiredCredential("old", verifier), new DesiredCredential("new", verifier)],
            Rotation = new CredentialRotation(Guid.NewGuid(), "old", "new")
        };
        using HttpResponseMessage rotated = await management.PutAsJsonAsync(path, rotation, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        string acknowledgement = await rotated.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromHours(23));
        using HttpResponseMessage retry = await management.PutAsJsonAsync(path, rotation, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(acknowledgement, await retry.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using HttpClient client = new() { BaseAddress = new Uri(ingress.Urls.Single()) };
        client.DefaultRequestHeaders.Add("X-Wallow-Environment", "test");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "old.application-secret");
        using HttpResponseMessage overlap = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, overlap.StatusCode);
        await control.StopAsync(TestContext.Current.CancellationToken);
        await using WebApplication restartedControl = await GatewayControl.CreateAsync(database, "management-secret", clock);
        await restartedControl.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient restartedManagement = new() { BaseAddress = new Uri(restartedControl.Urls.Single()) };
        restartedManagement.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "management-secret");
        using HttpResponseMessage persistedRetry = await restartedManagement.PutAsJsonAsync(path, rotation, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(acknowledgement, await persistedRetry.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using HttpResponseMessage nextRevision = await restartedManagement.PutAsJsonAsync(path, rotation with { Revision = 3 }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, nextRevision.StatusCode);
        RegistrationAcknowledgement? persisted = await nextRevision.Content.ReadFromJsonAsync<RegistrationAcknowledgement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new DateTimeOffset(2026, 9, 8, 12, 0, 0, TimeSpan.Zero), persisted?.PreviousCredentialExpiresAt);
        await restartedControl.StopAsync(TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromHours(1));
        using HttpResponseMessage expired = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "new.application-secret");
        using HttpResponseMessage replacement = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, replacement.StatusCode);
    }

    [Theory]
    [InlineData("/v1/traces", "application/json", null, 204)]
    [InlineData("/v1/metrics", "application/x-protobuf", null, 204)]
    [InlineData("/v1/logs", "text/plain", null, 415)]
    [InlineData("/v1/logs", "application/json", "gzip", 415)]
    public async Task IngressEnforcesFixedProtocolContract(string route, string mediaType, string? encoding, int status)
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "registry.db");
        WebApplicationBuilder collectorBuilder = WebApplication.CreateSlimBuilder();
        await using WebApplication collector = collectorBuilder.Build();
        collector.Urls.Add("http://127.0.0.1:0");
        collector.MapPost("/v1/{signal}", () => Results.NoContent());
        await collector.StartAsync(TestContext.Current.CancellationToken);
        await using WebApplication control = await GatewayControl.CreateAsync(database, "management-secret", TimeProvider.System);
        await control.StartAsync(TestContext.Current.CancellationToken);
        await using WebApplication ingress = GatewayIngress.Create(database, new Uri(collector.Urls.Single()), TimeProvider.System);
        await ingress.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient management = new() { BaseAddress = new Uri(control.Urls.Single()) };
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "management-secret");
        DesiredRegistration desired = new(1, "client-a", "application-a", "browser-a", "server-a",
            ["test"], RegistrationState.Enabled,
            [new DesiredCredential("credential-a", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("application-secret"))))], null);
        using HttpResponseMessage provisioned = await management.PutAsJsonAsync($"/control/v1/registrations/{Guid.NewGuid()}", desired, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, provisioned.StatusCode);
        using HttpClient client = new() { BaseAddress = new Uri(ingress.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "credential-a.application-secret");
        client.DefaultRequestHeaders.Add("X-Wallow-Environment", "test");
        using ByteArrayContent body = new("{}"u8.ToArray());
        body.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        if (encoding is not null)
        {
            body.Headers.ContentEncoding.Add(encoding);
        }
        using HttpResponseMessage response = await client.PostAsync(route, body, TestContext.Current.CancellationToken);
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Fact]
    public async Task RateLimitedRegistrationDoesNotConsumeAnotherRegistrationsAllowance()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "registry.db");
        WebApplicationBuilder collectorBuilder = WebApplication.CreateSlimBuilder();
        await using WebApplication collector = collectorBuilder.Build();
        collector.Urls.Add("http://127.0.0.1:0");
        collector.MapPost("/v1/logs", () => Results.NoContent());
        await collector.StartAsync(TestContext.Current.CancellationToken);
        await using WebApplication control = await GatewayControl.CreateAsync(database, "management-secret", TimeProvider.System);
        await control.StartAsync(TestContext.Current.CancellationToken);
        await using WebApplication ingress = GatewayIngress.Create(database, new Uri(collector.Urls.Single()), TimeProvider.System);
        await ingress.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient management = new() { BaseAddress = new Uri(control.Urls.Single()) };
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "management-secret");
        string verifier = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("application-secret")));
        foreach (string credential in new[] { "noisy", "quiet" })
        {
            DesiredRegistration desired = new(1, credential, credential, "browser", "server", ["test"], RegistrationState.Enabled,
                [new DesiredCredential(credential, verifier)], null);
            using HttpResponseMessage provisioned = await management.PutAsJsonAsync($"/control/v1/registrations/{Guid.NewGuid()}", desired, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, provisioned.StatusCode);
        }
        using HttpClient client = new() { BaseAddress = new Uri(ingress.Urls.Single()) };
        client.DefaultRequestHeaders.Add("X-Wallow-Environment", "test");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "noisy.application-secret");
        bool rejected = false;
        for (int attempt = 0; attempt < 200; attempt++)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
            rejected |= response.StatusCode == HttpStatusCode.TooManyRequests;
        }
        Assert.True(rejected);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "quiet.application-secret");
        using HttpResponseMessage quiet = await client.PostAsJsonAsync("/v1/logs", new { }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, quiet.StatusCode);
    }

    [Fact]
    public async Task AcknowledgementsAreTypedBoundedAndIsolatedFromCredentials()
    {
        const string json = "application/json";
        const string protobuf = "application/x-protobuf";
        const string diagnostic = "backend-secret-message";
        const int limit = 1024 * 1024;
        using TemporaryRegistry registry = new();
        CancellationToken token = TestContext.Current.CancellationToken;
        int calls = 0;
        int status = 200;
        int received = 0;
        bool redirected = false;
        byte[] reply = [];
        string responseType = protobuf;
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        await using WebApplication collector = builder.Build();
        collector.Urls.Add("http://127.0.0.1:0");
        collector.MapPost("/v1/{signal}", async (HttpContext context) =>
        {
            calls++;
            Assert.Equal("Bearer collector-secret", context.Request.Headers.Authorization.ToString());
            Assert.Equal("server-a", context.Request.Headers["X-Wallow-Service"].ToString());
            Assert.Empty(context.Request.Headers.Cookie.ToString());
            Assert.Empty(context.Request.Headers["baggage"].ToString());
            Assert.Empty(context.Request.Headers["traceparent"].ToString());
            await context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted);
            received = checked((int)context.Request.ContentLength!.Value);
            if (status == 307)
            {
                context.Response.Redirect("/redirect", permanent: false, preserveMethod: true);
                return;
            }
            if (status == 408)
            {
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
                return;
            }
            context.Response.Headers.RetryAfter = "7";
            context.Response.Headers.SetCookie = "backend=private";
            context.Response.ContentType = responseType;
            context.Response.StatusCode = status;
            await context.Response.Body.WriteAsync(reply, context.RequestAborted);
        });
        collector.MapPost("/redirect", () => { redirected = true; });
        await collector.StartAsync(token);
        await using WebApplication control = await GatewayControl.CreateAsync(registry.Database, "management-secret", TimeProvider.System);
        await control.StartAsync(token);
        using HttpClient management = new() { BaseAddress = new Uri(control.Urls.Single()) };
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "management-secret");
        DesiredRegistration desired = new(1, "client-a", "application-a", "browser-a", "server-a",
            ["test"], RegistrationState.Enabled,
            [new DesiredCredential("credential-a", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("application-secret"))))], null);
        using HttpResponseMessage provisioned = await management.PutAsJsonAsync($"/control/v1/registrations/{Guid.NewGuid()}", desired, cancellationToken: token);
        Assert.Equal(HttpStatusCode.OK, provisioned.StatusCode);
        GatewayHealth health = new();
        await using WebApplication ingress = GatewayIngress.Create(registry.Database, new Uri(collector.Urls.Single()),
            TimeProvider.System, collectorSecret: "collector-secret", health: health);
        await ingress.StartAsync(token);
        using HttpClient client = new() { BaseAddress = new Uri(ingress.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "credential-a.application-secret");
        client.DefaultRequestHeaders.Add("X-Wallow-Environment", "test");
        client.DefaultRequestHeaders.Add("X-Wallow-Service", "forged");
        client.DefaultRequestHeaders.Add("baggage", "sensitive=private");

        async Task<byte[]> ExchangeAsync(string route, string contentType, byte[] payload, int expected)
        {
            using ByteArrayContent content = new(payload);
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            using HttpResponseMessage response = await client.PostAsync(route, content, token);
            Assert.Equal(expected, (int)response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.Null(response.Headers.Location);
            Assert.Equal(expected is 429 or 503 && status == expected ? TimeSpan.FromSeconds(7) : null, response.Headers.RetryAfter?.Delta);
            Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(token);
            Assert.DoesNotContain(diagnostic, Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
            return bytes;
        }

        Assert.Empty(await ExchangeAsync("/v1/logs", protobuf, new byte[limit], 200));
        Assert.Equal(limit, received);
        byte[] oversized = await ExchangeAsync("/v1/logs", protobuf, new byte[limit + 1], 413);
        Assert.Equal((int)Google.Rpc.Code.ResourceExhausted, Google.Rpc.Status.Parser.ParseFrom(oversized).Code);
        Assert.Equal(1, calls);
        using StringContent faro = new("{\"logs\":[{\"message\":\"" + new string('x', limit - 40) + "\"}]}", Encoding.UTF8, json);
        Assert.True(faro.Headers.ContentLength <= limit);
        using HttpResponseMessage rewritten = await client.PostAsync("/faro", faro, token);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, rewritten.StatusCode);

        reply = new ExportTraceServiceResponse
        {
            PartialSuccess = new ExportTracePartialSuccess { RejectedSpans = 3, ErrorMessage = diagnostic },
        }.ToByteArray();
        ExportTraceServiceResponse partial = ExportTraceServiceResponse.Parser.ParseFrom(
            await ExchangeAsync("/v1/traces", protobuf, [], 200));
        Assert.Equal(3, partial.PartialSuccess.RejectedSpans);
        Assert.NotEmpty(partial.PartialSuccess.ErrorMessage);
        responseType = json;
        reply = "{\"partialSuccess\":{\"rejectedDataPoints\":\"2\"}}"u8.ToArray();
        byte[] rejected = await ExchangeAsync("/v1/metrics", json, "{}"u8.ToArray(), 200);
        Assert.Equal(2, ExportMetricsServiceResponse.Parser.ParseJson(Encoding.UTF8.GetString(rejected)).PartialSuccess.RejectedDataPoints);
        reply = Encoding.UTF8.GetBytes("{\"partialSuccess\":{\"errorMessage\":\"" + diagnostic + "\"}}");
        byte[] warned = await ExchangeAsync("/v1/logs", json, "{}"u8.ToArray(), 200);
        Assert.NotEmpty(ExportLogsServiceResponse.Parser.ParseJson(Encoding.UTF8.GetString(warned)).PartialSuccess.ErrorMessage);

        reply = Encoding.UTF8.GetBytes(diagnostic);
        foreach (int result in new[] { 200, 400, 429, 503, 307 })
        {
            status = result;
            byte[] failure = await ExchangeAsync("/v1/logs", json, "{}"u8.ToArray(), result is 200 or 307 ? 500 : result);
            Assert.NotEqual(0, Google.Rpc.Status.Parser.ParseJson(Encoding.UTF8.GetString(failure)).Code);
        }
        Assert.False(redirected);
        reply = new byte[65537];
        status = 200;
        await ExchangeAsync("/v1/logs", json, "{}"u8.ToArray(), 500);
        status = 400;
        await ExchangeAsync("/v1/logs", json, "{}"u8.ToArray(), 400);
        status = 408;
        await ExchangeAsync("/v1/logs", json, "{}"u8.ToArray(), 503);
        await using WebApplication scrape = health.Create(registry.Database);
        await scrape.StartAsync(token);
        using HttpClient monitor = new();
        string metrics = await monitor.GetStringAsync(scrape.Urls.Single() + "/metrics", token);
        Assert.Contains("wallow_gateway_collector_rejected_total{signal=\"traces\"} 3", metrics, StringComparison.Ordinal);
        Assert.Contains("wallow_gateway_collector_rejected_total{signal=\"metrics\"} 2", metrics, StringComparison.Ordinal);
        Assert.Contains("wallow_gateway_collector_warnings_total{signal=\"logs\"} 1", metrics, StringComparison.Ordinal);
        Assert.Contains("wallow_gateway_invalid_acknowledgements_total{signal=\"logs\"} 2", metrics, StringComparison.Ordinal);
        Assert.Contains("wallow_gateway_collector_responses_total{signal=\"logs\",status=\"0\"} 1", metrics, StringComparison.Ordinal);
        Assert.Contains("wallow_gateway_registration_info{service_namespace=\"application-a\"", metrics, StringComparison.Ordinal);
        Assert.DoesNotContain("credential-a", metrics, StringComparison.Ordinal);
        Assert.DoesNotContain("forged", metrics, StringComparison.Ordinal);
    }

    private sealed class TemporaryRegistry : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("gateway-");
        public string Database => Path.Combine(_directory.FullName, "registry.db");

        public void Dispose() => _directory.Delete(recursive: true);
    }
}
