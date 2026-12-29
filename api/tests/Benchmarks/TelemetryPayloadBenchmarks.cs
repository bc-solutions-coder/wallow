using BenchmarkDotNet.Attributes;

namespace Wallow.Benchmarks;

[MemoryDiagnoser]
[ShortRunJob]
public sealed class TelemetryPayloadBenchmarks : IDisposable
{
    private readonly MemoryStream _buffer = new();

    [Params(4096, 131072)]
    public int PayloadSize { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _buffer.SetLength(PayloadSize);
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
        using ReadOnlyMemoryContent content = new(_buffer.GetBuffer().AsMemory(0, checked((int)_buffer.Length)));
        await content.CopyToAsync(Stream.Null);
    }

    public void Dispose() => _buffer.Dispose();
}
