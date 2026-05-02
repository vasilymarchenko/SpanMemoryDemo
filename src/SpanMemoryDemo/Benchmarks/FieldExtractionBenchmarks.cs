using BenchmarkDotNet.Attributes;

namespace SpanMemoryDemo.Benchmarks;

// Compares three approaches to parsing pipe-delimited log lines into structs.
// The goal is to show how much allocation happens *during* the parse loop,
// not just at the point where you finally materialise strings.
[MemoryDiagnoser]
public class FieldExtractionBenchmarks
{
    private string _allText = string.Empty;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _allText = File.ReadAllText(DemoRuntime.LogFilePath);
    }

    // Baseline: the idiomatic-but-expensive approach.
    //
    // For every line this allocates:
    //   • one string[]  from Split('|')
    //   • four new string objects  (one per field, even for lines you skip)
    //   • one extra string from TrimEnd('\r')
    //
    // With 100 000 lines that is ~500 000 short-lived heap objects per call.
    [Benchmark(Baseline = true)]
    public List<LogEntry> Extract_StringSplit()
    {
        var results = new List<LogEntry>(100_000);
        var lines = _allText.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd('\r');
            var parts = line.Split('|');
            if (parts.Length < 4)
            {
                continue;
            }

            results.Add(new LogEntry(parts[0], parts[1], parts[2], parts[3]));
        }

        return results;
    }

    // Step 1 of 2: eliminate intermediate allocations. Final strings still required.
    //
    // ReadOnlySpan<char> is a ref struct (stack-only). Slicing it with [..] or
    // IndexOf is pure pointer arithmetic — no heap activity at all.
    //
    // This method still calls ToString() four times per line → 400 000 string
    // allocations across 100 000 lines. That is unavoidable here because LogEntry
    // holds plain strings, representing the realistic case where a downstream
    // consumer (serialiser, DB call, external API) demands materialised strings.
    //
    // What Span *does* eliminate is everything that happened *before* those four
    // strings in Extract_StringSplit: the string[] from Split(), the discarded
    // string copies for lines with < 4 fields, and the TrimEnd() copy. That was
    // ~2 extra heap objects per line — gone.
    //
    // The next method (Extract_MemorySlice) shows how to eliminate the 400 000
    // final strings too, by switching the result type to ReadOnlyMemory<char>.
    [Benchmark]
    public List<LogEntry> Extract_SpanSlice()
    {
        var results = new List<LogEntry>(100_000);
        ReadOnlySpan<char> remaining = _allText.AsSpan(); // zero-cost view, no copy

        while (!remaining.IsEmpty)
        {
            var newline = remaining.IndexOf('\n');
            var line = newline >= 0 ? remaining[..newline] : remaining;      // pointer + length, no alloc
            remaining = newline >= 0 ? remaining[(newline + 1)..] : default; // advance the window

            if (!line.IsEmpty && line[^1] == '\r')
            {
                line = line[..^1]; // strip CR — still just a pointer adjustment
            }

            var first = line.IndexOf('|');
            if (first < 0)
            {
                continue;
            }

            var afterFirst = line[(first + 1)..];
            var second = afterFirst.IndexOf('|');
            if (second < 0)
            {
                continue;
            }

            var afterSecond = afterFirst[(second + 1)..];
            var third = afterSecond.IndexOf('|');
            if (third < 0)
            {
                continue;
            }

            var timestamp = line[..first];
            var level = afterFirst[..second];
            var service = afterSecond[..third];
            var message = afterSecond[(third + 1)..];

            // Four ToString() calls: the only allocations this method makes.
            // 4 strings × 100 000 lines = 400 000 allocations — unavoidable as
            // long as the result type requires strings. See Extract_MemorySlice
            // for how to drop this to zero by changing the result type.
            results.Add(new LogEntry(timestamp.ToString(), level.ToString(), service.ToString(), message.ToString()));
        }

        return results;
    }

    // Step 2 of 2: eliminate the final 400 000 strings too.
    //
    // Why not just use Span everywhere?
    // Span<T> is a ref struct and cannot be stored in a class, array, List<T>, or
    // any other heap-allocated type. The moment you write `results.Add(...)` you
    // need something that can live on the heap. ReadOnlyMemory<char> is a regular
    // struct: it holds a reference to the original string plus an offset/length
    // pair, so it is safe to box, store in collections, and pass across await
    // boundaries.
    //
    // The trade-off: the caller receives slices into _allText. As long as
    // _allText is alive, the slices are valid. If you need the strings to outlive
    // the source buffer, you must call .ToString() on each field yourself — at
    // which point you are back to 400 000 allocations, same as Extract_SpanSlice.
    // The gain is that you control *when* that cost is paid, and you only pay it
    // for fields you actually use.
    //
    // The trick: use Span temporarily for fast index arithmetic (lineSpan),
    // then slice the Memory<char> using the same integer offsets for storage.
    // No character data is ever copied.
    [Benchmark]
    public List<LogEntrySpan> Extract_MemorySlice()
    {
        var results = new List<LogEntrySpan>(100_000);
        ReadOnlyMemory<char> remaining = _allText.AsMemory(); // heap-safe view, no copy

        while (!remaining.IsEmpty)
        {
            var newline = remaining.Span.IndexOf('\n');
            var line = newline >= 0 ? remaining[..newline] : remaining;
            remaining = newline >= 0 ? remaining[(newline + 1)..] : default;

            if (!line.IsEmpty && line.Span[^1] == '\r')
            {
                line = line[..^1];
            }

            // Extract a temporary Span for index arithmetic only — Span is faster
            // to slice/index than going through Memory.Span on every call.
            // We never store lineSpan; it is discarded at the end of this iteration.
            var lineSpan = line.Span;
            var first = lineSpan.IndexOf('|');
            if (first < 0)
            {
                continue;
            }

            var second = lineSpan[(first + 1)..].IndexOf('|');
            if (second < 0)
            {
                continue;
            }

            var secondAbsolute = first + 1 + second;
            var third = lineSpan[(secondAbsolute + 1)..].IndexOf('|');
            if (third < 0)
            {
                continue;
            }

            var thirdAbsolute = secondAbsolute + 1 + third;

            // Slice the Memory<char> (not the Span) so the results are heap-safe.
            // These are zero-copy: each field is just (pointer-into-_allText, offset, length).
            var timestamp = line[..first];
            var level = line[(first + 1)..secondAbsolute];
            var service = line[(secondAbsolute + 1)..thirdAbsolute];
            var message = line[(thirdAbsolute + 1)..];

            results.Add(new LogEntrySpan(timestamp, level, service, message));
        }

        return results;
    }
}

// Standard result type: each field is a fully materialised string.
// Used by Extract_StringSplit and Extract_SpanSlice.
public readonly record struct LogEntry(string Timestamp, string Level, string Service, string Message);

// Zero-copy result type: each field is a slice of the original string buffer.
// Calling .ToString() on any field allocates a string on demand; until then,
// no character data is copied. Used by Extract_MemorySlice.
public readonly record struct LogEntrySpan(
    ReadOnlyMemory<char> Timestamp,
    ReadOnlyMemory<char> Level,
    ReadOnlyMemory<char> Service,
    ReadOnlyMemory<char> Message);
