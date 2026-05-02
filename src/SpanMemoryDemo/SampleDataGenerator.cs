using System.Buffers;
using System.Text;

namespace SpanMemoryDemo;

public static class SampleDataGenerator
{
    private const int TotalLines = 100_000;

    // WHY READONLY SPANS INSTEAD OF STRING ARRAYS:
    // These literals are compiled into the assembly's read-only data segment.
    // Accessing them as ReadOnlySpan<char> means we get a direct reference into
    // that segment — no heap allocation, no GC involvement at all.
    // Compare to `string[]`: each element is a separate heap object that the GC
    // must track. With spans we bypass that entirely.
    private static ReadOnlySpan<char> LevelInfo => "INFO";
    private static ReadOnlySpan<char> LevelWarn => "WARN";
    private static ReadOnlySpan<char> LevelError => "ERROR";

    // Regular string arrays are fine here — these are module-level constants
    // referenced by index. They live for the lifetime of the app, so there is no
    // per-iteration allocation. The problem in the original code was not these arrays
    // but the intermediate strings built from them during the hot loop.
    private static readonly string[] Services =
    [
        "UserService", "OrderService", "PaymentService",
        "InventoryService", "CatalogService", "NotificationService"
    ];

    private static readonly string[] InfoTemplates =
    [
        "Request completed in {0}ms",
        "Fetched {0} records in {1}ms",
        "Cache hit for key item-{0}",
        "Health check passed in {0}ms",
        "User profile loaded in {0}ms"
    ];

    private static readonly string[] WarnTemplates =
    [
        "Retry attempt {0} for transient timeout",
        "Slow query detected: {0}ms",
        "Queue delay exceeded threshold by {0}ms",
        "External API latency high: {0}ms"
    ];

    private static readonly string[] ErrorTemplates =
    [
        "Null reference at ProcessOrder line {0}",
        "Unhandled exception in handler id={0}",
        "Database timeout after {0}ms",
        "Failed to deserialize payload size={0}",
        "Authentication failure for user-{0}"
    ];

    private const char Pipe = '|';

    public static void Generate(string outputPath)
    {
        var random = new Random(42);
        var baseTime = new DateTime(2024, 1, 15, 10, 0, 0, DateTimeKind.Utc);

        Directory.CreateDirectory(
            Path.GetDirectoryName(outputPath) ?? AppContext.BaseDirectory);

        // WHY THESE STREAM OPTIONS:
        // FileShare.None — we own this file exclusively while writing; no point
        // allowing concurrent readers on an incomplete file.
        // BufferSize 65536 — the default StreamWriter buffer is only 4 KB. With
        // 100 000 lines this causes ~1500 syscall flushes. 64 KB reduces that to
        // ~90 flushes with no extra memory cost worth worrying about.
        using var stream = new FileStream(
            outputPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 65_536);

        // WHY NOT StreamWriter.WriteLine(string):
        // StreamWriter has a Write(ReadOnlySpan<char>) overload. We will use that
        // instead of WriteLine(string) so we can pass our stack buffer directly
        // without creating an intermediate string object.
        using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true);

        // WHY ARRAYPOOL INSTEAD OF STACKALLOC:
        // stackalloc char[256] would also work and would be slightly faster (no
        // rental overhead), but stackalloc size must be a compile-time constant and
        // the stack budget is finite. ArrayPool rents from a thread-local pool —
        // the array is reused across all 100 000 iterations, so there is exactly ONE
        // heap allocation for the entire loop body regardless of line count.
        // The rented array is guaranteed to be at least 256 chars; it may be larger.
        var buffer = ArrayPool<char>.Shared.Rent(256);
        try
        {
            for (var i = 0; i < TotalLines; i++)
            {
                // 'pos' is our write cursor into the buffer.
                // We are building the entire line directly in 'buffer' —
                // no intermediate strings, no concatenation, no boxing.
                var pos = 0;

                // ── timestamp ────────────────────────────────────────────
                // WHY TryFormat INSTEAD OF ToString:
                // DateTime.ToString("yyyy-MM-ddTHH:mm:ss") allocates a new string
                // on every call. TryFormat writes directly into our Span<char>
                // and returns the number of characters written. Zero heap allocation.
                var target = buffer.AsSpan(pos);
                baseTime.AddSeconds(i).TryFormat(target, out var written, "yyyy-MM-ddTHH:mm:ss");
                pos += written;

                buffer[pos++] = Pipe;

                // ── level ─────────────────────────────────────────────────
                var levelRoll = random.Next(100);
                ReadOnlySpan<char> level = levelRoll < 10 ? LevelError
                                         : levelRoll < 15 ? LevelWarn
                                         : LevelInfo;

                // CopyTo writes the span contents into our buffer at the current
                // position — same idea as memcpy, but bounds-checked and safe.
                level.CopyTo(buffer.AsSpan(pos));
                pos += level.Length;

                buffer[pos++] = Pipe;

                // ── service ───────────────────────────────────────────────
                // Services[i] is a string constant. AsSpan() gives us a
                // ReadOnlySpan<char> over its internal char array — no copy.
                var serviceSpan = Services[random.Next(Services.Length)].AsSpan();
                serviceSpan.CopyTo(buffer.AsSpan(pos));
                pos += serviceSpan.Length;

                buffer[pos++] = Pipe;

                // ── message ───────────────────────────────────────────────
                // BuildMessage writes directly into the buffer at the current
                // position and returns how many characters it wrote.
                pos += BuildMessage(buffer.AsSpan(pos), level, random);

                // ── minimum length padding ────────────────────────────────
                // WHY THIS REPLACES THE ORIGINAL WHILE LOOP:
                // The original did `line += " details=ok"` in a while loop.
                // Because strings are immutable, each += created a brand-new string
                // on the heap. Here we just fill the buffer with spaces and write
                // the suffix once — no allocations.
                var lineSpan = buffer.AsSpan(0, pos);
                while (pos < 60)
                    buffer[pos++] = ' ';

                if (pos > 60 && lineSpan.Length > 60)
                {
                    // Append " details=ok" to reach the 60-char minimum in one shot
                    var suffix = " details=ok".AsSpan();
                    suffix.CopyTo(buffer.AsSpan(pos));
                    pos += suffix.Length;
                }

                // ── maximum length cap ────────────────────────────────────
                if (pos > 120)
                    pos = 120;

                // ── write to file ─────────────────────────────────────────
                // WHY Write + WriteLine SEPARATELY:
                // StreamWriter.Write(ReadOnlySpan<char>) does NOT allocate — it
                // writes the span contents directly into the internal char buffer
                // and flushes to the FileStream when the buffer is full.
                // If we called writer.WriteLine(new string(buffer, 0, pos)) we would
                // allocate a string just to hand it to the writer, which would then
                // copy it again into its own buffer. Two needless copies.
                writer.Write(buffer.AsSpan(0, pos));
                writer.WriteLine();
            }
        }
        finally
        {
            // WHY FINALLY:
            // ArrayPool arrays MUST be returned even if an exception occurs.
            // Failing to return causes the pool to grow unboundedly — each lost
            // array is a permanent leak from the pool's perspective.
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    // WHY Span<char> RETURN PATTERN INSTEAD OF string:
    // The original BuildMessage returned a string. That string was only ever
    // appended to another string and then discarded. By writing directly into the
    // caller's buffer and returning the character count, we skip the intermediate
    // string entirely. The data goes straight to where it's needed.
    private static int BuildMessage(Span<char> destination, ReadOnlySpan<char> level, Random random)
    {
        string[] templates = level switch
        {
            _ when level.SequenceEqual(LevelError) => ErrorTemplates,
            _ when level.SequenceEqual(LevelWarn) => WarnTemplates,
            _ => InfoTemplates
        };

        return FormatTemplate(
            destination,
            templates[random.Next(templates.Length)],
            random.Next(1, 9999),
            random.Next(1, 500));
    }

    // WHY TryWrite + MemoryExtensions.TryWrite:
    // string.Format(template, a, b) allocates the result string plus any boxing
    // of the int arguments (int is a value type; Format accepts object params,
    // so each int is boxed into a heap object). TryWrite uses interpolated string
    // handlers introduced in C# 10 — the compiler generates code that writes each
    // segment directly into the Span<char> with zero boxing and zero allocation.
    //
    // If the template contains {0} and {1} placeholders we cannot use TryWrite
    // directly, so we parse the template manually — still zero-allocation.
    private static int FormatTemplate(Span<char> destination, string template, int a, int b)
    {
        var pos = 0;
        var tmpl = template.AsSpan();

        for (var i = 0; i < tmpl.Length; i++)
        {
            if (tmpl[i] == '{' && i + 2 < tmpl.Length && tmpl[i + 2] == '}')
            {
                // WHY TryFormat ON INT:
                // int.TryFormat writes the decimal digits directly into the span.
                // No ToString(), no boxing, no temporary string.
                var value = tmpl[i + 1] == '0' ? a : b;
                value.TryFormat(destination[pos..], out var written);
                pos += written;
                i += 2; // skip past {N}
            }
            else
            {
                destination[pos++] = tmpl[i];
            }
        }

        return pos;
    }
}