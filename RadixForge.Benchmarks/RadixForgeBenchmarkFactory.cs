// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal static class RadixForgeBenchmarkFactory
{
    public static RadixIndex<string, string> Create(
        StringComparison keyComparison = StringComparison.Ordinal,
        RadixIndexMutationMode mutationMode = RadixIndexMutationMode.Buffered,
        int automaticCompactionThreshold = 0)
        => new(
            keyComparison == StringComparison.Ordinal
                ? RadixKeyCodecs.Utf16Ordinal
                : RadixKeyCodecs.Utf16OrdinalIgnoreCase,
            options: new RadixIndexOptions
            {
                MutationMode = mutationMode,
                AutomaticCompactionThreshold = automaticCompactionThreshold
            },
            itemEqualityComparer: StringComparer.Ordinal);
}
