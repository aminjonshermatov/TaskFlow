```

BenchmarkDotNet v0.15.8, Linux Ubuntu 26.04.1 LTS (Resolute Raccoon)
AMD Ryzen 7 PRO 8840HS w/ Radeon 780M Graphics 1.10GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 10.0.115
  [Host]   : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4
  ShortRun : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4

Job=ShortRun  IterationCount=3  LaunchCount=1  
WarmupCount=3  

```
| Method                 | Mean     | Error    | StdDev   | Ratio | RatioSD | Gen0   | Gen1   | Allocated | Alloc Ratio |
|----------------------- |---------:|---------:|---------:|------:|--------:|-------:|-------:|----------:|------------:|
| ParseAndSerializeLines | 32.73 μs | 14.95 μs | 0.819 μs |  1.00 |    0.03 | 3.9978 | 0.1221 |  32.75 KB |        1.00 |
| ParseAndSliceRawLines  | 30.82 μs | 33.89 μs | 1.858 μs |  0.94 |    0.05 | 3.9978 | 0.1221 |  32.75 KB |        1.00 |
