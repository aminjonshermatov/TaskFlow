using BenchmarkDotNet.Running;

using TaskFlow.Benchmarks;

BenchmarkSwitcher.FromAssembly(typeof(LogArchiveRowBenchmarks).Assembly).Run(args);
