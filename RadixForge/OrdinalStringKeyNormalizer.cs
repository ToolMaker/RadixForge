// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Buffers;
using System.Text;

namespace RadixForge;

internal static class OrdinalStringKeyNormalizer
{
    // Shared across all indexes. Only the non-ASCII, non-surrogate path
    // needs the table. Its size is independent of the keys and scripts used.
    private static class BmpFolds
    {
        internal const int Capacity = 4096;
        internal static readonly int[] Entries = new int[Capacity];
    }

    public static void NormalizeInto(ReadOnlySpan<char> source, Span<char> destination)
    {
        if (destination.Length < source.Length)
        {
            throw new ArgumentException("The destination is too short.", nameof(destination));
        }

        var offset = 0;
        while (offset < source.Length)
        {
            if (char.IsAscii(source[offset]))
            {
                // Ascii.ToUpper stops just before the first non-ASCII code unit.
                Ascii.ToUpper(source[offset..], destination[offset..], out var written);
                offset += written;
                continue;
            }

            if (!char.IsSurrogate(source[offset]))
            {
                destination[offset] = FoldBmpUnit(source[offset]);
                offset++;
                continue;
            }

            if (Rune.DecodeFromUtf16(source[offset..], out var value, out var consumed) != OperationStatus.Done)
            {
                // Preserve an unpaired surrogate exactly as the ordinal codec does.
                destination[offset] = source[offset];
                offset++;
                continue;
            }

            FoldOrdinalIgnoreCase(value).EncodeToUtf16(destination[offset..]);
            offset += consumed;
        }
    }

    private static char FoldBmpUnit(char value)
    {
        // Publish the original and folded code units in one atomic word.
        // A collision or a concurrent replacement can only cause a cache miss.
        // The initial zero word never matches because ASCII is handled above.
        ref var entry = ref BmpFolds.Entries[value & (BmpFolds.Capacity - 1)];
        var pair = Volatile.Read(ref entry);
        if (pair >>> 16 == value)
        {
            return (char)(pair & 0xffff);
        }

        var folded = FoldOrdinalIgnoreCase(new Rune(value)).Value;
        Volatile.Write(ref entry, (value << 16) | folded);
        return (char)folded;
    }

    private static bool AreOrdinalIgnoreCaseEquivalent(Rune left, Rune right)
    {
        Span<char> leftBuffer = stackalloc char[2];
        Span<char> rightBuffer = stackalloc char[2];
        var leftLength = left.EncodeToUtf16(leftBuffer);
        var rightLength = right.EncodeToUtf16(rightBuffer);

        return MemoryExtensions.Equals(
            (ReadOnlySpan<char>)leftBuffer[..leftLength],
            rightBuffer[..rightLength],
            StringComparison.OrdinalIgnoreCase);
    }

    private static Rune FoldOrdinalIgnoreCase(Rune value)
    {
        var upper = Rune.ToUpperInvariant(value);
        return upper.Utf16SequenceLength == value.Utf16SequenceLength
            && AreOrdinalIgnoreCaseEquivalent(value, upper)
                ? upper
                : value;
    }
}
