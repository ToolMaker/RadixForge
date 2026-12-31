// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge;

/// <summary>
/// Estimates the work of rewriting affected postings relative to indexing every
/// target row. This is independent of when a caller asks for compaction.
/// </summary>
internal readonly record struct CompactionWork(
    int TargetRows,
    long EditedSlots,
    long SourceWindows,
    long TargetWindows,
    long EditedWindows,
    int DistinctPostings,
    bool ReuseKeys)
{
    public bool PreferPatch(long headroomBytes)
    {
        // Charge some work for row identity even when all strings are shorter
        // than a trigram. A replacement touches both the old and the new text.
        const double rowWeight = 4;
        var fullWork = TargetWindows + rowWeight * TargetRows;
        var patchWork = EditedWindows + rowWeight * EditedSlots;
        if (fullWork == 0)
        {
            return false;
        }

        // Repeated windows share postings. With many distinct grams the changes
        // dictionary and sparse merges become expensive sooner. Calibrated on
        // several corpora, this allows roughly 38-56% equal-length replacements
        // when keys are reused. Rebuilding the item map reduces the allowance.
        var diversity = DistinctPostings / Math.Max(1d, SourceWindows);
        var crossover = 1.0 + (ReuseKeys ? 0.125 : 0) - Math.Min(0.375, 3 * diversity);

        // A pressure hint, not a reservation or a guarantee about heap size.
        // Prefer sharing on repetitive input. On diverse input, avoid creating
        // a large change map alongside two already large posting dictionaries.
        var fullAllocationEstimate = 64d * TargetRows + 8d * TargetWindows + 64d * DistinctPostings;
        if (headroomBytes < fullAllocationEstimate * 2)
        {
            crossover += diversity < 0.05 ? 0.125 : -0.125;
        }

        return patchWork <= crossover * fullWork;
    }

    public static long MemoryHeadroom()
    {
        var info = GC.GetGCMemoryInfo();
        var heap = info.TotalAvailableMemoryBytes > 0
            ? info.TotalAvailableMemoryBytes - info.HeapSizeBytes
            : long.MaxValue;
        var system = info.HighMemoryLoadThresholdBytes > 0
            ? info.HighMemoryLoadThresholdBytes - info.MemoryLoadBytes
            : long.MaxValue;
        return Math.Max(0L, Math.Min(heap, system));
    }
}
