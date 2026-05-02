using BenchmarkDotNet.Attributes;
using System.Text;

namespace SpanMemoryDemo.Benchmarks;

// Answers the question: why does Memory<T> exist at all — why not just use Span<T> everywhere?
//
// The answer is await. When an async method hits an await point, the CLR suspends the current
// stack frame and may resume it on a different thread. The compiler handles this by transforming
// the method into a state machine class, where local variables that survive suspension become
// fields of that class.
//
// Span<T> is a ref struct — it cannot be a field of any class, by design. The compiler will
// refuse to compile any async method where a Span<T> variable needs to survive an await.
// Memory<T> is an ordinary struct with no such restriction: it holds a managed reference plus
// an offset/length pair, lives on the heap, and is perfectly safe to capture in a state machine.
[MemoryDiagnoser]
public class AsyncPipelineBenchmarks
{
    // In LineSearchBenchmarks, ErrorToken was a `private static ReadOnlySpan<byte>` property —
    // that works because the span never crossed an await point.
    // Here the same token is stored as a byte[] field because async state machines cannot
    // capture ref structs. Both are allocated once; byte[] just has to live on the heap.
    private static readonly byte[] ErrorTokenBytes = "ERROR"u8.ToArray();

    // Reused for every WriteAsync call — one allocation for the entire benchmark run
    // rather than one per matching line.
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    private string _allText = string.Empty;
    private byte[] _allBytes = [];

    [GlobalSetup]
    public void GlobalSetup()
    {
        _allText = File.ReadAllText(DemoRuntime.LogFilePath);
        _allBytes = File.ReadAllBytes(DemoRuntime.LogFilePath);
    }

    // Baseline: string-based, two-pass approach.
    //
    // Pass 1 (sync): split the full text, filter matching lines into a List<string>.
    //   • Split('\n') allocates ~100 000 substrings.
    //   • TrimEnd('\r') allocates a further string per line.
    //   • matchingLines holds ~10 000 strings (~10% are ERROR lines).
    //
    // Pass 2 (async): encode and write each matching line.
    //   • GetBytes(line) allocates a fresh byte[] per line — ~10 000 byte array
    //     allocations, each sized to the line length.
    //   • Two awaits per matching line (content + newline).
    //
    // The core problem: GetBytes produces a temporary byte[] that is used once
    // and immediately discarded. There is no way to avoid this while the method
    // signature works with strings.
    [Benchmark(Baseline = true)]
    public async Task<long> Async_StringBased()
    {
        var matchingLines = new List<string>();
        var lines = _allText.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
            {
                matchingLines.Add(line);
            }
        }

        await using var stream = new MemoryStream();
        foreach (var line in matchingLines)
        {
            var bytes = Encoding.UTF8.GetBytes(line);  // allocates a new byte[] every iteration
            await stream.WriteAsync(bytes);
            await stream.WriteAsync(NewLine);
        }

        return stream.Length;
    }

    // Zero allocations in the search and write loop.
    //
    // `remaining` is a ReadOnlyMemory<byte> — a (reference, offset, length) triple.
    // It survives every await suspension because Memory<T> is an ordinary struct; the
    // async state machine stores it as a field with no issue.
    //
    // Span is still used for index arithmetic — but only momentarily, before any await:
    //   remaining.Span.IndexOf(...)  — borrows a Span, completes, Span is gone.
    //   line.Span[^1]                — same: used and discarded before the await below.
    // The compiler allows this because those Span values never need to survive suspension.
    //
    // stream.WriteAsync(line) uses the WriteAsync(ReadOnlyMemory<byte>) overload.
    // The runtime passes the memory slice directly to the underlying I/O machinery —
    // no intermediate byte[] copy is made.
    [Benchmark]
    public async Task<long> Async_MemoryByte()
    {
        await using var stream = new MemoryStream();
        ReadOnlyMemory<byte> remaining = _allBytes.AsMemory(); // zero-copy view, no allocation

        while (!remaining.IsEmpty)
        {
            var newline = remaining.Span.IndexOf((byte)'\n'); // Span borrowed temporarily — safe before await
            var line = newline >= 0 ? remaining[..newline] : remaining;
            remaining = newline >= 0 ? remaining[(newline + 1)..] : default;

            if (!line.IsEmpty && line.Span[^1] == (byte)'\r') // Span borrowed temporarily — safe before await
            {
                line = line[..^1];
            }

            if (line.Span.IndexOf(ErrorTokenBytes) >= 0) // Span borrowed temporarily — safe before await
            {
                await stream.WriteAsync(line);    // passes Memory<byte> directly — no byte[] copy
                await stream.WriteAsync(NewLine); // reuses the static field — no allocation
            }
        }

        return stream.Length;
    }
}
