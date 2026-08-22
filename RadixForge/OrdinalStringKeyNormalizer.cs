using System.Buffers;
using System.Text;

namespace RadixForge;

internal static class OrdinalStringKeyNormalizer
{
    public static string Normalize(string key, StringComparison comparison)
    {
        if (comparison == StringComparison.Ordinal || !RequiresNormalization(key))
        {
            return key;
        }

        return string.Create(
            key.Length,
            key,
            static (destination, source) => NormalizeInto(source, destination));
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
        if (value.IsAscii)
        {
            return Rune.ToUpperInvariant(value);
        }

        var upper = Rune.ToUpperInvariant(value);
        return upper.Utf16SequenceLength == value.Utf16SequenceLength
            && AreOrdinalIgnoreCaseEquivalent(value, upper)
                ? upper
                : value;
    }

    private static void NormalizeInto(string source, Span<char> destination)
    {
        var sourceIndex = 0;
        var destinationIndex = 0;
        while (sourceIndex < source.Length)
        {
            var status = Rune.DecodeFromUtf16(
                source.AsSpan(sourceIndex),
                out var value,
                out var consumed);
            if (status != OperationStatus.Done)
            {
                destination[destinationIndex++] = source[sourceIndex++];
                continue;
            }

            var folded = FoldOrdinalIgnoreCase(value);
            destinationIndex += folded.EncodeToUtf16(destination[destinationIndex..]);
            sourceIndex += consumed;
        }
    }

    private static bool RequiresNormalization(string key)
    {
        var index = 0;
        while (index < key.Length)
        {
            var status = Rune.DecodeFromUtf16(key.AsSpan(index), out var value, out var consumed);
            if (status != OperationStatus.Done)
            {
                index++;
                continue;
            }

            if (FoldOrdinalIgnoreCase(value) != value)
            {
                return true;
            }

            index += consumed;
        }

        return false;
    }
}
