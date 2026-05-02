```

BenchmarkDotNet v0.15.0, Windows 11 (10.0.26100.8246/24H2/2024Update/HudsonValley)
Intel Core i7-10850H CPU 2.70GHz (Max: 2.71GHz), 1 CPU, 12 logical and 6 physical cores
.NET SDK 10.0.102
  [Host]     : .NET 10.0.2 (10.0.225.61305), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.2 (10.0.225.61305), X64 RyuJIT AVX2


```
| Method              | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0      | Gen1      | Gen2     | Allocated  | Alloc Ratio |
|-------------------- |----------:|----------:|----------:|------:|--------:|----------:|----------:|---------:|-----------:|------------:|
| Search_ReadAllLines |  3.522 ms | 0.0179 ms | 0.0149 ms |  1.00 |    0.01 |         - |         - |        - |          - |          NA |
| Search_StringSplit  | 52.945 ms | 1.3566 ms | 3.7817 ms | 15.03 |    1.07 | 6400.0000 | 2500.0000 | 500.0000 | 39055389 B |          NA |
| Search_SpanChar     |  4.938 ms | 0.0981 ms | 0.2567 ms |  1.40 |    0.07 |         - |         - |        - |          - |          NA |
| Search_SpanByte     |  2.903 ms | 0.0579 ms | 0.1130 ms |  0.82 |    0.03 |         - |         - |        - |          - |          NA |
