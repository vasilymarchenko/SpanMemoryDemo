```

BenchmarkDotNet v0.15.0, Windows 11 (10.0.26100.8246/24H2/2024Update/HudsonValley)
Intel Core i7-10850H CPU 2.70GHz (Max: 2.71GHz), 1 CPU, 12 logical and 6 physical cores
.NET SDK 10.0.102
  [Host]     : .NET 10.0.2 (10.0.225.61305), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.2 (10.0.225.61305), X64 RyuJIT AVX2


```
| Method            | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0      | Gen1      | Gen2      | Allocated | Alloc Ratio |
|------------------ |----------:|----------:|----------:|------:|--------:|----------:|----------:|----------:|----------:|------------:|
| Async_StringBased | 64.733 ms | 1.2865 ms | 3.0073 ms |  1.00 |    0.07 | 7125.0000 | 3625.0000 | 1000.0000 |  40.61 MB |        1.00 |
| Async_MemoryByte  |  4.346 ms | 0.0862 ms | 0.1620 ms |  0.07 |    0.00 |   78.1250 |   58.5938 |   58.5938 |      2 MB |        0.05 |
