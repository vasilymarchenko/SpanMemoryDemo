```

BenchmarkDotNet v0.15.0, Windows 11 (10.0.26100.8246/24H2/2024Update/HudsonValley)
Intel Core i7-10850H CPU 2.70GHz (Max: 2.71GHz), 1 CPU, 12 logical and 6 physical cores
.NET SDK 10.0.102
  [Host]     : .NET 10.0.2 (10.0.225.61305), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.2 (10.0.225.61305), X64 RyuJIT AVX2


```
| Method              | Mean       | Error     | StdDev    | Ratio | RatioSD | Gen0       | Gen1      | Gen2      | Allocated | Alloc Ratio |
|-------------------- |-----------:|----------:|----------:|------:|--------:|-----------:|----------:|----------:|----------:|------------:|
| Extract_StringSplit | 173.736 ms | 3.3614 ms | 7.2357 ms |  1.00 |    0.06 | 12333.3333 | 7000.0000 | 1666.6667 |  70.12 MB |        1.00 |
| Extract_SpanSlice   |  80.814 ms | 1.5992 ms | 3.8622 ms |  0.47 |    0.03 |  4875.0000 | 2875.0000 |  875.0000 |  27.53 MB |        0.39 |
| Extract_MemorySlice |   7.546 ms | 0.1493 ms | 0.1777 ms |  0.04 |    0.00 |   226.5625 |  226.5625 |  226.5625 |    6.1 MB |        0.09 |
