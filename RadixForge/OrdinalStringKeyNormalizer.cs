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
