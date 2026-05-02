# SpanMemoryDemo

A .NET 10 console app that demonstrates `Span<T>` and `Memory<T>` zero-allocation patterns using [BenchmarkDotNet](https://benchmarkdotnet.org/). The scenario is realistic: searching and parsing structured log files.

---

## Purpose

Most allocation guides show toy examples. This project shows the patterns in context:

- **Why** each approach allocates what it does
- **When** `Span<T>` is enough and when you need `Memory<T>`
- **What the GC actually sees** — via the `Allocated` column in BenchmarkDotNet output

The goal is to give you something concrete to reference in a design discussion or code review, not just a number that says "Span is faster".

---

## Project structure

```
SpanMemoryDemo/
├── SpanMemoryDemo.slnx                        ← .NET 10 XML solution format
└── src/SpanMemoryDemo/
    ├── SpanMemoryDemo.csproj
    ├── Program.cs                             ← CLI entry point
    ├── SampleDataGenerator.cs                 ← zero-allocation log file generator
    └── Benchmarks/
        ├── LineSearchBenchmarks.cs            ← Span<char> and Span<byte> search
        ├── FieldExtractionBenchmarks.cs       ← Span<char> and Memory<char> parsing
        └── AsyncPipelineBenchmarks.cs         ← Memory<byte> across await boundaries
```

---

## Sample data

`SampleDataGenerator` creates `logs.txt` (~100 000 lines) in the binary output folder:

```
2024-01-15T10:23:41|INFO|UserService|Request completed in 42ms
2024-01-15T10:23:42|ERROR|OrderService|Null reference at ProcessOrder line 87
2024-01-15T10:23:43|WARN|PaymentService|Slow query detected: 381ms
```

Distribution: ~10% `ERROR`, ~5% `WARN`, ~85% `INFO`. Fixed seed (`Random(42)`) so the file is identical across machines.

The generator itself is also zero-allocation in the hot loop: it uses `ArrayPool<char>` for a reusable line buffer, `DateTime.TryFormat` instead of `ToString()`, and `int.TryFormat` instead of `string.Format()`. It demonstrates that the same patterns apply outside benchmarks too.

---

## Benchmarks

All three benchmark classes carry `[MemoryDiagnoser]`. The `Allocated` column is the primary output — it shows bytes allocated *per operation*, which is what drives GC pressure.

---

### `LineSearchBenchmarks` — counting `ERROR` lines

All four methods return the same `int`. The difference is entirely in allocations.

| Method | Approach | Key cost |
|---|---|---|
| `Search_ReadAllLines` *(baseline)* | `File.ReadAllLines()` + `string.Contains` | ~100k string objects already on heap |
| `Search_StringSplit` | `ReadAllText()` + `Split('\n')` + `Contains` | ~100k new substrings inside the timed region |
| `Search_SpanChar` | Pre-read `string` → `AsSpan()` → manual `IndexOf('\n')` loop → `span.Contains` | Zero allocations — every line is a `(pointer, length)` pair on the stack |
| `Search_SpanByte` | Pre-read `byte[]` → `AsSpan()` → byte-level search | No UTF-8 decode at all; fastest because it never touches `char` |

**What to watch in the output:** `Search_SpanChar` cuts allocations by ~85% vs the baseline. `Search_SpanByte` cuts them further — down to near zero — because it stays in bytes for the entire search.

---

### `FieldExtractionBenchmarks` — parsing pipe-delimited fields

All three methods parse every line into a `(Timestamp, Level, Service, Message)` result. This shows the progressive elimination of intermediate allocations.

| Method | Result type | Allocations per line |
|---|---|---|
| `Extract_StringSplit` *(baseline)* | `LogEntry` (4 × `string`) | `string[]` from `Split('|')` + 4 field strings + `TrimEnd` copy = ~6 objects |
| `Extract_SpanSlice` | `LogEntry` (4 × `string`) | 4 `ToString()` calls only — the parse loop itself is zero-alloc |
| `Extract_MemorySlice` | `LogEntrySpan` (4 × `ReadOnlyMemory<char>`) | **Zero** — fields are offset/length slices into the original string |

**Key teaching point:** `Extract_SpanSlice` and `Extract_MemorySlice` prove that the expensive part of `Split` is not the search — it is the allocation of intermediate objects you immediately discard. `Extract_MemorySlice` defers all string materialisation to the consumer; you only pay for the fields you actually use.

**Why `Memory<char>` and not `Span<char>` for the result?** `Span<T>` is a `ref struct` — it cannot be stored in a `List<T>` or any other heap-allocated type. `ReadOnlyMemory<char>` is an ordinary struct that holds a reference + offset + length. It is heap-safe and collection-safe, at the cost of losing the stack-only performance guarantee.

---

### `AsyncPipelineBenchmarks` — writing matches to a stream asynchronously

This benchmark exists to answer one specific question: *"if Span is better, why does `Memory<T>` exist?"*

| Method | Approach | Per-match cost |
|---|---|---|
| `Async_StringBased` *(baseline)* | Filter to `List<string>`, then `Encoding.UTF8.GetBytes(line)` per match | One `byte[]` allocation per matching line (~10k total) |
| `Async_MemoryByte` | Slice `byte[]` into `ReadOnlyMemory<byte>` windows, pass directly to `WriteAsync` | Zero — `Stream.WriteAsync(ReadOnlyMemory<byte>)` needs no intermediate copy |

**Why `Span<T>` cannot work here:** `Span<T>` is a `ref struct`. When an `async` method hits an `await`, the compiler converts the method into a state machine class where locals that survive suspension become fields. A `ref struct` cannot be a class field — by design. `Memory<T>` has no such restriction: it survives suspension, lives on the heap, and is exactly why `Stream.WriteAsync` accepts `Memory<byte>` rather than `Span<byte>`.

---

## How to run

### Prerequisites

- .NET 10 SDK
- Windows/Linux/macOS

### Generate the sample data

```bash
dotnet run --project src/SpanMemoryDemo/SpanMemoryDemo.csproj -- --generate
```

This writes `logs.txt` to the binary output folder. The `--benchmark` command also generates the file automatically if it is missing.

### Run all benchmarks

BenchmarkDotNet requires **Release mode** to produce valid results. Debug builds disable optimizations that are the entire point of `Span<T>`.

```bash
dotnet run --project src/SpanMemoryDemo/SpanMemoryDemo.csproj -c Release -- --benchmark
```

Results are printed to the console and saved to `BenchmarkDotNet.Artifacts/` as HTML, markdown, and CSV.

### Actual benchmark results

The latest benchmark markdown reports are tracked in this repository:

- [LineSearchBenchmarks results](Benchmark.Results/SpanMemoryDemo.Benchmarks.LineSearchBenchmarks-report-github.md)
- [FieldExtractionBenchmarks results](Benchmark.Results/SpanMemoryDemo.Benchmarks.FieldExtractionBenchmarks-report-github.md)
- [AsyncPipelineBenchmarks results](Benchmark.Results/SpanMemoryDemo.Benchmarks.AsyncPipelineBenchmarks-report-github.md)

### Print usage

```bash
dotnet run --project src/SpanMemoryDemo/SpanMemoryDemo.csproj
```

---

## Reading the output

The most important column is `Allocated`:

```
| Method                  | Mean      | Allocated  |
|------------------------ |----------:|-----------:|
| Search_ReadAllLines     | 45.3 ms   | 38.2 MB    |
| Search_StringSplit      | 38.1 ms   | 31.4 MB    |
| Search_SpanChar         | 18.7 ms   |  4.1 MB    |
| Search_SpanByte         | 12.2 ms   |  0.8 MB    |
```

Lower `Allocated` means fewer GC collections, lower pause times, and better throughput under load — even when `Mean` differences seem modest in a single-threaded benchmark.
