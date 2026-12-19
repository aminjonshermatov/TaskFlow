```

BenchmarkDotNet v0.15.8, Linux Ubuntu 26.04.1 LTS (Resolute Raccoon)
AMD Ryzen 7 PRO 8840HS w/ Radeon 780M Graphics 1.10GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 10.0.115
  [Host]   : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4
  ShortRun : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4

Job=ShortRun  IterationCount=3  LaunchCount=1  
WarmupCount=3  

```
| Method         | Mean     | Error     | StdDev   | Gen0      | Gen1     | Gen2     | Allocated |
|--------------- |---------:|----------:|---------:|----------:|---------:|---------:|----------:|
| WriteAndFinish | 9.040 ms | 23.927 ms | 1.312 ms | 1000.0000 | 546.8750 | 546.8750 |   9.65 MB |
