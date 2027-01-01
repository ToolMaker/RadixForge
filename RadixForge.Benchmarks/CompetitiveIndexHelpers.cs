// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using KTrie;
using TrieHard.PrefixLookup;

namespace RadixForge.Benchmarks;

internal static class CompetitiveIndexHelpers
{
    // Build, retained-memory, read and replacement trials start with the
    // same individual inserts. All keys are unique in the common fixture.
    public static RadixIndex<string, string> BuildDirect(
        KeyValuePair<string, string>[] entries, StringComparison comparison)
    {
        var index = RadixForgeBenchmarkFactory.Create(comparison, RadixIndexMutationMode.Direct);
        foreach (var entry in entries)
        {
            index.Add(entry.Key, entry.Value);
        }

        return index;
    }

    public static TrieDictionary<string> BuildKTrie(
        KeyValuePair<string, string>[] entries, StringComparison comparison)
    {
        var index = CreateKTrie(comparison);
        foreach (var entry in entries)
        {
            index.Add(entry.Key, entry.Value);
        }

        return index;
    }

    public static PrefixLookup<string> BuildPrefixLookup(
        KeyValuePair<string, string>[] entries, StringComparison comparison)
    {
        var index = CreatePrefixLookup(comparison);
        foreach (var entry in entries)
        {
            index[entry.Key] = entry.Value;
        }

        return index;
    }

    public static Dictionary<string, string> BuildDictionary(
        KeyValuePair<string, string>[] entries, StringComparison comparison)
    {
        var comparer = comparison == StringComparison.Ordinal
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var index = new Dictionary<string, string>(entries.Length, comparer);
        foreach (var entry in entries)
        {
            index.Add(entry.Key, entry.Value);
        }

        return index;
    }

    public static TrieDictionary<string> CreateKTrie(StringComparison comparison)
        => new(comparison == StringComparison.Ordinal
            ? EqualityComparer<char>.Default
            : AsciiOrdinalIgnoreCaseCharComparer.Instance);

    public static PrefixLookup<string> CreatePrefixLookup(StringComparison comparison)
        => new(caseSensitive: comparison == StringComparison.Ordinal);

    public static KeyValuePair<string, string>[] PrepareEntries(
        IReadOnlyList<KeyValuePair<string, string>> source,
        StringComparison comparison)
    {
        if (comparison == StringComparison.Ordinal)
        {
            return source.ToArray();
        }

        return source
            .Select(static (entry, index) => new KeyValuePair<string, string>(
                ApplyMixedAsciiCase(entry.Key, index),
                entry.Value))
            .ToArray();
    }

    public static string PrepareQuery(string value, StringComparison comparison)
        => comparison == StringComparison.Ordinal ? value : value.ToUpperInvariant();

    public static int LowerBound(
        IReadOnlyList<KeyValuePair<string, string>> entries,
        string key,
        StringComparer comparer)
    {
        var low = 0;
        var high = entries.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (comparer.Compare(entries[middle].Key, key) < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private static string ApplyMixedAsciiCase(string value, int seed)
    {
        var characters = value.ToCharArray();
        for (var index = 0; index < characters.Length; index++)
        {
            var character = characters[index];
            if (character is < 'a' or > 'z')
            {
                continue;
            }

            characters[index] = ((index + seed) & 1) == 0
                ? char.ToUpperInvariant(character)
                : character;
        }

        return new string(characters);
    }

    private sealed class AsciiOrdinalIgnoreCaseCharComparer : IEqualityComparer<char>
    {
        public static AsciiOrdinalIgnoreCaseCharComparer Instance { get; } = new();

        public bool Equals(char x, char y)
            => FoldAscii(x) == FoldAscii(y);

        public int GetHashCode(char value)
            => FoldAscii(value).GetHashCode();

        private static char FoldAscii(char value)
            => value is >= 'a' and <= 'z'
                ? (char)(value - ('a' - 'A'))
                : value;
    }
}
