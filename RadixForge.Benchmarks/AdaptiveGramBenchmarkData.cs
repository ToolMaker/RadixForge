// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal static class AdaptiveGramBenchmarkData
{
    public const string BroadNeedle = "record-";
    public const string OnePercentNeedle = "one-percent-token";
    public const string RareNeedle = "record-00054321";
    // Keep the original literal and corpus. Every hundredth row is already
    // assigned to OnePercentNeedle, leaving nine rows per hundred here.
    public const string NinePercentNeedle = "ten-percent-token";
    public const string TwoCharacterNeedle = "or";

    public static string[] CreateValues(int count)
    {
        var values = new string[count];
        for (var id = 0; id < count; id++)
        {
            var mixedA = unchecked((uint)(id * 2_654_435_761));
            var mixedB = unchecked((uint)((id + 17) * 2_246_822_519));
            var selectivityToken = id % 100 == 0
                ? OnePercentNeedle
                : id % 10 == 0
                    ? NinePercentNeedle
                    : "ordinary-content";
            values[id] = $"record-{id:D8}-{mixedA:x8}-{selectivityToken}-{mixedB:x8}";
        }

        return values;
    }
}
