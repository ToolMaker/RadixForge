// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Diagnostics;
using System.Text.Json;

namespace RadixForge.Benchmarks;

internal static class RetainedMemoryProbe
{
    public static void Run(string scenario)
    {
        switch (scenario)
        {
            case "build":
                MeasureBuild();
                break;
            case "churn":
                MeasureChurn();
                break;
            case "all":
                MeasureBuild();
                MeasureChurn();
                break;
            default:
                throw new ArgumentException($"Unknown retained-memory scenario '{scenario}'.");
        }
    }

    private static void MeasureBuild()
    {
        const int count = 50_000;
        var entries = BenchmarkData.CreateUniqueEntries(count);
        ForceCollection();
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();
        using var index = RadixForgeBenchmarkFactory.Create();

        index.AddRange(entries);
        index.Compact();
        stopwatch.Stop();
        ForceCollection();
        var after = GC.GetTotalMemory(forceFullCollection: true);

        Write(new
        {
            Scenario = "retained-memory-build",
            Count = index.Count,
            BuildMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            RetainedManagedBytes = after - before,
            BytesPerEntry = (after - before) / (double)count
        });

        GC.KeepAlive(index);
        GC.KeepAlive(entries);
    }

    private static void MeasureChurn()
    {
        const int count = 25_000;
        var initial = BenchmarkData.CreateUniqueEntries(count);
        var replacements = BenchmarkData.CreateReplacementEntries(initial);
        ForceCollection();
        var before = GC.GetTotalMemory(forceFullCollection: true);
        using var index = RadixForgeBenchmarkFactory.Create();

        index.AddRange(initial);
        index.Compact();
        ForceCollection();
        var afterBuild = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();

        for (var id = 0; id < initial.Length; id++)
        {
            index.Remove(initial[id].Key, initial[id].Value);
            index.Add(replacements[id].Key, replacements[id].Value);
        }

        index.Compact();
        stopwatch.Stop();
        ForceCollection();
        var afterChurn = GC.GetTotalMemory(forceFullCollection: true);

        Write(new
        {
            Scenario = "retained-memory-churn",
            Count = index.Count,
            InitialRetainedManagedBytes = afterBuild - before,
            RetainedManagedBytesAfterReplacement = afterChurn - before,
            GrowthBytes = afterChurn - afterBuild,
            GrowthPercent = (afterChurn - afterBuild) / (double)(afterBuild - before) * 100,
            ReplacementMilliseconds = stopwatch.Elapsed.TotalMilliseconds
        });

        GC.KeepAlive(index);
        GC.KeepAlive(initial);
        GC.KeepAlive(replacements);
    }

    internal static void ForceCollection()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    internal static void Write(object result)
    {
        Console.WriteLine(JsonSerializer.Serialize(
            result,
            new JsonSerializerOptions { WriteIndented = true }));
    }
}
