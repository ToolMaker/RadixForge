// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal static class PrototypeBenchmarkValidator
{
    public static void Run()
    {
        ValidateStringReads();
        ValidateNumericReads();
        ValidateBuilds();
        ValidateMutations();
        Console.WriteLine("Prototype benchmark adapters returned matching checksums and counts.");
    }

    private static void ValidateBuilds()
    {
        var benchmarks = new PrototypeBuildBenchmarks();
        benchmarks.Setup();
        var results = new[]
        {
            benchmarks.Build_RadixForge(),
            benchmarks.Build_PathCompressedChar(),
            benchmarks.Build_ByteRadixUtf8_Core(),
            benchmarks.Build_ByteRadixUtf8_EndToEnd(),
            benchmarks.Build_ByteRadixUtf16_Core(),
            benchmarks.Build_ByteRadixUtf16_EndToEnd(),
            benchmarks.Build_PatriciaUtf8_Core(),
            benchmarks.Build_PatriciaUtf8_EndToEnd(),
            benchmarks.Build_PrefixLookup(),
            benchmarks.Build_KTrie(),
            benchmarks.Build_Dictionary()
        };
        AssertEqual(results, "Prototype build counts differ.");
    }

    private static void ValidateMutations()
    {
        var benchmarks = new PrototypeMutationBenchmarks();
        benchmarks.SetupData();
        var results = new List<int>();

        benchmarks.SetupIteration();
        results.Add(benchmarks.Replace5000_RadixForge());
        benchmarks.ValidateRadixReplacement();
        benchmarks.SetupIteration();
        results.Add(benchmarks.Replace5000_PathCompressedChar());
        benchmarks.SetupIteration();
        results.Add(benchmarks.Replace5000_ByteRadixUtf8_Core());
        benchmarks.SetupIteration();
        results.Add(benchmarks.Replace5000_ByteRadixUtf8_EndToEnd());
        benchmarks.SetupIteration();
        results.Add(benchmarks.Replace5000_ByteRadixUtf16_Core());
        benchmarks.SetupIteration();
        results.Add(benchmarks.Replace5000_PatriciaUtf8_Core());
        benchmarks.SetupIteration();
        results.Add(benchmarks.Replace5000_KTrie());
        benchmarks.ValidateKTrieReplacement();
        benchmarks.SetupIteration();
        results.Add(benchmarks.Replace5000_Dictionary());
        benchmarks.ValidateDictionaryReplacement();
        benchmarks.Cleanup();

        AssertEqual(results, "Prototype mutation counts differ.");
    }

    private static void ValidateNumericReads()
    {
        var benchmarks = new PrototypeNumericReadBenchmarks();
        benchmarks.Setup();
        AssertEqual(
            [benchmarks.Exact_Dictionary(), benchmarks.Exact_ByteRadix(), benchmarks.Exact_Patricia()],
            "Numeric exact checksums differ.");
        AssertEqual(
            [
                benchmarks.HighByteRange_ByteRadix(),
                benchmarks.HighByteRange_Patricia(),
                benchmarks.HighByteRange_SortedArray(),
                benchmarks.HighByteRange_DictionaryScan()
            ],
            "Numeric range checksums differ.");
    }

    private static void ValidateStringReads()
    {
        var benchmarks = new PrototypeStringReadBenchmarks();
        benchmarks.Setup();
        try
        {
            benchmarks.ValidateProductionResults();
            AssertEqual(
                [
                    benchmarks.Exact_RadixForge(),
                    benchmarks.Exact_PathCompressedChar(),
                    benchmarks.Exact_ByteRadixUtf8_Core(),
                    benchmarks.Exact_ByteRadixUtf8_EndToEnd(),
                    benchmarks.Exact_ByteRadixUtf16_Core(),
                    benchmarks.Exact_ByteRadixUtf16_EndToEnd(),
                    benchmarks.Exact_PatriciaUtf8_Core(),
                    benchmarks.Exact_PatriciaUtf8_EndToEnd(),
                    benchmarks.Exact_PrefixLookup(),
                    benchmarks.Exact_KTrie(),
                    benchmarks.Exact_Dictionary()
                ],
                "String exact checksums differ.");

            AssertEqual(
                [
                    benchmarks.Prefix50_RadixForgeIterator(),
                    benchmarks.Prefix50_RadixForgeVisitor(),
                    benchmarks.Prefix50_PathCompressedChar(),
                    benchmarks.Prefix50_ByteRadixUtf8_Core(),
                    benchmarks.Prefix50_ByteRadixUtf8_EndToEnd(),
                    benchmarks.Prefix50_ByteRadixUtf16_Core(),
                    benchmarks.Prefix50_PatriciaUtf8_Core(),
                    benchmarks.Prefix50_KTrie()
                ],
                "Selective string prefix checksums differ.");

            AssertEqual(
                [
                    benchmarks.Prefix5000_RadixForgeIterator(),
                    benchmarks.Prefix5000_RadixForgeVisitor(),
                    benchmarks.Prefix5000_PathCompressedChar(),
                    benchmarks.Prefix5000_ByteRadixUtf8_Core(),
                    benchmarks.Prefix5000_ByteRadixUtf8_EndToEnd(),
                    benchmarks.Prefix5000_ByteRadixUtf16_Core(),
                    benchmarks.Prefix5000_PatriciaUtf8_Core(),
                    benchmarks.Prefix5000_KTrie()
                ],
                "Broad string prefix checksums differ.");
        }
        finally
        {
            benchmarks.Cleanup();
        }
    }

    private static void AssertEqual(IReadOnlyList<int> values, string message)
    {
        for (var index = 1; index < values.Count; index++)
        {
            if (values[index] != values[0])
            {
                throw new InvalidOperationException($"{message} Expected {values[0]}, found {values[index]} at index {index}.");
            }
        }
    }

    private static void AssertEqual(IReadOnlyList<long> values, string message)
    {
        for (var index = 1; index < values.Count; index++)
        {
            if (values[index] != values[0])
            {
                throw new InvalidOperationException($"{message} Expected {values[0]}, found {values[index]} at index {index}.");
            }
        }
    }
}
