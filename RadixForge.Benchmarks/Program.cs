// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;

namespace RadixForge.Benchmarks;

internal static class Program
{
    private const string ArtifactsEnvironmentVariable = "RADIX_FORGE_BENCHMARK_ARTIFACTS";

    public static void Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--retained-memory", StringComparison.Ordinal))
        {
            RetainedMemoryProbe.Run(args.Skip(1).FirstOrDefault() ?? "all");
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--validate-competitors", StringComparison.Ordinal))
        {
            CompetitiveBenchmarkValidator.Run();
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--competitive-memory", StringComparison.Ordinal))
        {
            CompetitiveRetainedMemoryProbe.Run(args.Skip(1).FirstOrDefault() ?? "all");
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--validate-prototypes", StringComparison.Ordinal))
        {
            PrototypeValidator.Run();
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--validate-substring-reference", StringComparison.Ordinal))
        {
            new SubstringReferenceValidator().RunAsync().GetAwaiter().GetResult();
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--validate-grams", StringComparison.Ordinal))
        {
            AdaptiveGramIndexBenchmarkValidator.Run();
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--prototype-memory", StringComparison.Ordinal))
        {
            PrototypeRetainedMemoryProbe.Run(args.Skip(1).FirstOrDefault() ?? "all");
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--validate-ranges", StringComparison.Ordinal))
        {
            RangeBenchmarkValidator.Run();
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--range-memory", StringComparison.Ordinal))
        {
            RangeRetainedMemoryProbe.Run(args.Skip(1).FirstOrDefault() ?? "all");
            return;
        }

        var artifactsPath = Environment.GetEnvironmentVariable(ArtifactsEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(artifactsPath))
        {
            artifactsPath = Path.Combine(AppContext.BaseDirectory, "BenchmarkDotNet.Artifacts");
        }

        var config = ManualConfig
            .Create(DefaultConfig.Instance)
            .AddJob(
                Job.Default
                    .WithId("Net10")
                    .WithLaunchCount(1)
                    .WithWarmupCount(3)
                    .WithIterationCount(8))
            .AddExporter(JsonExporter.Full)
            .WithArtifactsPath(Path.GetFullPath(artifactsPath));

        BenchmarkSwitcher
            .FromAssembly(typeof(Program).Assembly)
            .Run(args, config);
    }
}
