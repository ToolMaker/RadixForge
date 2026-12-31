// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Diagnostics;

namespace RadixForge.Benchmarks;

internal static class InterfaceDbRangeRetainedMemoryProbe
{
    private static readonly string[] Implementations =
    [
        "current",
        "sorted-list",
        "radix-direct",
        "radix-buffered",
        "packed-delta"
    ];

    public static void Run(
        string implementation,
        int distinctValueCount,
        int pendingReplacementCount)
    {
        if (!Implementations.Contains(implementation, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Unknown InterfaceDB range-memory implementation '{implementation}'.");
        }

        var entries = InterfaceDbRangeBenchmarkData.CreateEntries(distinctValueCount);
        var replacements = InterfaceDbRangeBenchmarkData.CreateReplacements(
            entries,
            distinctValueCount,
            pendingReplacementCount);
        RetainedMemoryProbe.ForceCollection();
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();
        var index = Build(implementation, entries);
        ApplyReplacements(index, replacements);
        stopwatch.Stop();
        RetainedMemoryProbe.ForceCollection();
        var retainedBytes = GC.GetTotalMemory(forceFullCollection: true) - before;

        RetainedMemoryProbe.Write(new
        {
            Scenario = "interface-db-range-retained-memory",
            Implementation = implementation,
            DistinctValueCount = distinctValueCount,
            PendingReplacementCount = pendingReplacementCount,
            Count = GetCount(index),
            PendingAdditions = GetPendingAdditionCount(index),
            PendingRemovals = GetPendingRemovalCount(index),
            BuildAndMutationMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            RetainedManagedBytes = retainedBytes,
            BytesPerRecord = retainedBytes / (double)entries.Length
        });

        (index as IDisposable)?.Dispose();
        GC.KeepAlive(index);
        GC.KeepAlive(entries);
        GC.KeepAlive(replacements);
    }

    private static object Build(
        string implementation,
        InterfaceDbRangeEntry[] entries)
        => implementation switch
        {
            "current" => new InterfaceDbCurrentRangeIndex(entries),
            "sorted-list" => new InterfaceDbSortedListRangeIndex(entries),
            "radix-direct" => new InterfaceDbRadixRangeIndex(
                entries,
                RadixIndexMutationMode.Direct),
            "radix-buffered" => new InterfaceDbRadixRangeIndex(
                entries,
                RadixIndexMutationMode.Buffered),
            "packed-delta" => new InterfaceDbPackedDeltaRangeIndex(entries),
            _ => throw new UnreachableException()
        };

    private static void ApplyReplacements(
        object index,
        IEnumerable<InterfaceDbRangeReplacement> replacements)
    {
        foreach (var replacement in replacements)
        {
            switch (index)
            {
                case InterfaceDbCurrentRangeIndex current:
                    current.Remove(replacement.OldEntry);
                    current.Add(replacement.NewEntry);
                    break;
                case InterfaceDbSortedListRangeIndex sortedList:
                    sortedList.Remove(replacement.OldEntry);
                    sortedList.Add(replacement.NewEntry);
                    break;
                case InterfaceDbRadixRangeIndex radix:
                    radix.Remove(replacement.OldEntry);
                    radix.Add(replacement.NewEntry);
                    break;
                case InterfaceDbPackedDeltaRangeIndex packed:
                    packed.Remove(replacement.OldEntry);
                    packed.Add(replacement.NewEntry);
                    break;
                default:
                    throw new UnreachableException();
            }
        }
    }

    private static int GetCount(object index)
        => index switch
        {
            InterfaceDbCurrentRangeIndex current => current.Count,
            InterfaceDbSortedListRangeIndex sortedList => sortedList.Count,
            InterfaceDbRadixRangeIndex radix => radix.Count,
            InterfaceDbPackedDeltaRangeIndex packed => packed.Count,
            _ => throw new UnreachableException()
        };

    private static int GetPendingAdditionCount(object index)
        => index switch
        {
            InterfaceDbRadixRangeIndex radix => radix.PendingAdditionCount,
            InterfaceDbPackedDeltaRangeIndex packed => packed.PendingAdditionCount,
            _ => 0
        };

    private static int GetPendingRemovalCount(object index)
        => index switch
        {
            InterfaceDbRadixRangeIndex radix => radix.PendingRemovalCount,
            InterfaceDbPackedDeltaRangeIndex packed => packed.PendingRemovalCount,
            _ => 0
        };
}
