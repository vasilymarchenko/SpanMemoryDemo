using BenchmarkDotNet.Attributes;

namespace SpanMemoryDemo.Benchmarks;

// Compares four approaches to counting lines that contain "ERROR".
// All methods return the same integer — the difference is entirely in
// allocations and how much work the GC has to do.
//
// All file I/O is done once in GlobalSetup so the timed region measures
// only parsing and search logic, making the comparison fair across methods.
[MemoryDiagnoser]
public class LineSearchBenchmarks
{
    // C# 11 UTF-8 string literal. "ERROR"u8 produces a ReadOnlySpan<byte>
    // whose bytes live in the assembly's read-only data section — no heap
    // allocation at all. It must be a property rather than a static readonly
    // field because ReadOnlySpan<T> is a ref struct and cannot be stored as
    // an instance or static field.
    private static ReadOnlySpan<byte> ErrorToken => "ERROR"u8;

    private string[] _allLines = Array.Empty<string>();
    private string _allText = string.Empty;
    private byte[] _allBytes = Array.Empty<byte>();

    [GlobalSetup]
    public void GlobalSetup()
    {
        _allLines = File.ReadAllLines(DemoRuntime.LogFilePath);
        _allText = File.ReadAllText(DemoRuntime.LogFilePath);
        _allBytes = File.ReadAllBytes(DemoRuntime.LogFilePath);
    }

    // Baseline: the most common first-draft implementation.
    //
    // Iterates over a pre-read string[] — one heap object per line already
    // exists before the loop starts (~100 000 strings). Contains() on each
    // string is straightforward but allocates nothing further.
    // The dominant cost is the sheer number of live string objects.
    [Benchmark(Baseline = true)]
    public int Search_ReadAllLines()
    {
        var count = 0;

        foreach (var line in _allLines)
        {
            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    // Still string-based, but starts from the single pre-read string instead
    // of a pre-split string[].
    //
    // Split('\n') allocates ~100 000 substrings inside the timed region, and
    // TrimEnd('\r') allocates a further string for every line with a trailing CR.
    // That is the cost this method measures vs. the baseline.
    [Benchmark]
    public int Search_StringSplit()
    {
        var count = 0;
        var lines = _allText.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    // Zero allocations during the search loop.
    //
    // AsSpan() is a zero-copy view over the existing string — no new object.
    // Each [..newline] slice is a (pointer, length) pair on the stack.
    // span.Contains("ERROR", OrdinalIgnoreCase) searches in-place; it does
    // not allocate a substring even for matching lines.
    //
    // The only output is an int — the GC sees nothing in this entire method.
    [Benchmark]
    public int Search_SpanChar()
    {
        var count = 0;
        ReadOnlySpan<char> remaining = _allText.AsSpan();

        while (!remaining.IsEmpty)
        {
            var newline = remaining.IndexOf('\n');
            ReadOnlySpan<char> line = newline >= 0 ? remaining[..newline] : remaining;
            remaining = newline >= 0 ? remaining[(newline + 1)..] : default;

            if (!line.IsEmpty && line[^1] == '\r')
            {
                line = line[..^1];
            }

            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    // Fastest variant: operates on raw bytes, never decodes UTF-8.
    //
    // Because the log file is ASCII-compatible, searching for "ERROR" in UTF-8
    // bytes is identical to searching in chars — each ASCII character is a
    // single byte. No encoding/decoding step is needed at all.
    //
    // IndexOf(ErrorToken) does a byte-exact (case-sensitive) match. This is
    // intentional: the sample data always uses uppercase ERROR, so a
    // case-insensitive byte search is unnecessary here. Adding it would
    // require a manual tolower loop and is out of scope for this demo.
    [Benchmark]
    public int Search_SpanByte()
    {
        var count = 0;
        ReadOnlySpan<byte> remaining = _allBytes.AsSpan();

        while (!remaining.IsEmpty)
        {
            var newline = remaining.IndexOf((byte)'\n');
            var line = newline >= 0 ? remaining[..newline] : remaining;
            remaining = newline >= 0 ? remaining[(newline + 1)..] : default;

            if (!line.IsEmpty && line[^1] == (byte)'\r')
            {
                line = line[..^1];
            }

            if (line.IndexOf(ErrorToken) >= 0)
            {
                count++;
            }
        }

        return count;
    }
}
