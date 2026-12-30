using BenchmarkDotNet.Attributes;
using Google.Protobuf;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OpenTelemetry.Proto.Trace.V1;

namespace Wallow.Benchmarks;

[MemoryDiagnoser]
// The pinned BenchmarkDotNet SDK validator cannot resolve the .NET 11 runtime.
// Its in-process toolchain generates a subclass of the benchmark type.
[InProcess]
public class TelemetryPayloadBenchmarks
{
    private ReadOnlyMemory<byte> _buffer;

    private readonly ExportTraceServiceRequest _batch = new();

    [Params(4096, 131072, 1048576)]
    public int PayloadSize { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        // Fill the same wire-size budget with synthetic spans for all three methods.
        ScopeSpans scope = new();
        ResourceSpans resource = new();
        resource.ScopeSpans.Add(scope);
        _batch.ResourceSpans.Add(resource);
        Span span = new() { Name = new string('x', 256), Kind = Span.Types.SpanKind.Server };
        int records = (PayloadSize - 32) / (span.CalculateSize() + 3);
        scope.Spans.AddRange(Enumerable.Repeat(span, records));
        _buffer = _batch.ToByteArray();
        if (_buffer.Length > PayloadSize) { throw new InvalidOperationException("Batch exceeded its wire budget."); }
    }

    [Benchmark(Baseline = true)]
    public async Task CopyPayload()
    {
        using ByteArrayContent content = new(_buffer.ToArray());
        await content.CopyToAsync(Stream.Null);
    }

    [Benchmark]
    public async Task ReusePayload()
    {
        using ReadOnlyMemoryContent content = new(_buffer);
        await content.CopyToAsync(Stream.Null);
    }

    [Benchmark]
    public byte[] SerializeProtobufBatch() => _batch.ToByteArray();
}
