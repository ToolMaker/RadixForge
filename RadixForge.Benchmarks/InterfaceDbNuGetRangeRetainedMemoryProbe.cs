// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Diagnostics;

namespace RadixForge.Benchmarks;

internal static class InterfaceDbNuGetRangeRetainedMemoryProbe
{
    private static readonly string[] Implementations =
    [
        "sorted-list",
        "radix",
        "packed",
        "c5",
        "kaos",
        "devam",
        "large-collections",
        "akade"
    ];

    public static void Run(
        string implementation,
        int distinctValueCount,
        int pendingReplacementCount)
    {
        if (!Implementations.Contains(implementation, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unknown NuGet range implementation '{implementation}'.");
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
            Scenario = "interface-db-nuget-range-retained-memory",
            Implementation = implementation,
            DistinctValueCount = distinctValueCount,
            PendingReplacementCount = pendingReplacementCount,
            Count = GetCount(index),
            BuildAndMutationMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            RetainedManagedBytes = retainedBytes,
            BytesPerRecord = retainedBytes / (double)entries.Length
        });

        (index as IDisposable)?.Dispose();
        GC.KeepAlive(index);
        GC.KeepAlive(entries);
        GC.KeepAlive(replacements);
    }

    private static object Build(string implementation, InterfaceDbRangeEntry[] entries)
        => implementation switch
        {
            "sorted-list" => new InterfaceDbSortedListRangeIndex(entries),
            "radix" => new InterfaceDbRadixRangeIndex(entries, RadixIndexMutationMode.Direct),
            "packed" => new InterfaceDbPackedDeltaRangeIndex(entries),
            "c5" => new InterfaceDbC5RangeIndex(entries),
            "kaos" => new InterfaceDbKaosRangeIndex(entries),
            "devam" => new InterfaceDbDevAmRangeIndex(entries),
            "large-collections" => new InterfaceDbLargeCollectionsRangeIndex(entries),
            "akade" => new InterfaceDbAkadeRangeIndex(entries),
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
                case InterfaceDbC5RangeIndex c5:
                    c5.Remove(replacement.OldEntry);
                    c5.Add(replacement.NewEntry);
                    break;
                case InterfaceDbKaosRangeIndex kaos:
                    kaos.Remove(replacement.OldEntry);
                    kaos.Add(replacement.NewEntry);
                    break;
                case InterfaceDbDevAmRangeIndex devAm:
                    devAm.Remove(replacement.OldEntry);
                    devAm.Add(replacement.NewEntry);
                    break;
                case InterfaceDbLargeCollectionsRangeIndex largeCollections:
                    largeCollections.Remove(replacement.OldEntry);
                    largeCollections.Add(replacement.NewEntry);
                    break;
                case InterfaceDbAkadeRangeIndex akade:
                    akade.Remove(replacement.OldEntry);
                    akade.Add(replacement.NewEntry);
                    break;
                default:
                    throw new UnreachableException();
            }
        }
    }

    private static int GetCount(object index)
        => index switch
        {
            InterfaceDbSortedListRangeIndex sortedList => sortedList.Count,
            InterfaceDbRadixRangeIndex radix => radix.Count,
            InterfaceDbPackedDeltaRangeIndex packed => packed.Count,
            InterfaceDbC5RangeIndex c5 => c5.Count,
            InterfaceDbKaosRangeIndex kaos => kaos.Count,
            InterfaceDbDevAmRangeIndex devAm => devAm.Count,
            InterfaceDbLargeCollectionsRangeIndex largeCollections => largeCollections.Count,
            InterfaceDbAkadeRangeIndex akade => akade.Count,
            _ => throw new UnreachableException()
        };
}
