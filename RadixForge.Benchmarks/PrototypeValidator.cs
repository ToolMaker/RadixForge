// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge.Benchmarks.Prototypes;
using System.Text;

namespace RadixForge.Benchmarks;

internal static class PrototypeValidator
{
    public static void Run()
    {
        ValidateStrings();
        ValidateStringCodecOrdering();
        ValidateIntegers();
        PrototypeBenchmarkValidator.Run();
        Console.WriteLine("Prototype validation passed: string and Int32 exact, prefix, replacement, removal, and ordering checks.");
    }

    private static void ValidateStringCodecOrdering()
    {
        string[] values =
        [
            "",
            "\0",
            "a",
            "z",
            "\uD7FF",
            "\uD800",
            "\U00010000",
            "\U0010FFFF",
            "\uE000",
            "\uFFFF"
        ];

        foreach (var left in values)
        {
            foreach (var right in values)
            {
                var ordinal = Math.Sign(StringComparer.Ordinal.Compare(left, right));
                var encoded = Math.Sign(
                    PrototypeKeyCodecs.EncodeUtf16BigEndian(left)
                        .AsSpan()
                        .SequenceCompareTo(PrototypeKeyCodecs.EncodeUtf16BigEndian(right)));
                Assert(ordinal == encoded, "UTF-16 big-endian codec does not preserve ordinal string ordering.");
            }
        }

        const string firstSupplementaryScalar = "\U00010000";
        const string firstPrivateUseBmpScalar = "\uE000";
        Assert(
            StringComparer.Ordinal.Compare(firstSupplementaryScalar, firstPrivateUseBmpScalar) < 0,
            "Expected UTF-16 ordinal comparison to order the high surrogate before U+E000.");
        Assert(
            PrototypeKeyCodecs.EncodeUtf8(firstSupplementaryScalar)
                .AsSpan()
                .SequenceCompareTo(PrototypeKeyCodecs.EncodeUtf8(firstPrivateUseBmpScalar)) > 0,
            "Expected UTF-8 scalar order to differ from UTF-16 ordinal order at the supplementary/BMP boundary.");
    }

    private static void ValidateStrings()
    {
        var entries = BenchmarkData.CreateUniqueEntries(10_000)
            .Select(static (entry, index) => new KeyValuePair<string, int>(entry.Key, index + 1))
            .Prepend(new KeyValuePair<string, int>("", 100_001))
            .Prepend(new KeyValuePair<string, int>("a", 100_002))
            .Prepend(new KeyValuePair<string, int>("ab", 100_003))
            .Prepend(new KeyValuePair<string, int>("abc", 100_004))
            .Prepend(new KeyValuePair<string, int>("abd", 100_005))
            .Prepend(new KeyValuePair<string, int>("a\0b", 100_006))
            .Prepend(new KeyValuePair<string, int>("café", 100_007))
            .Prepend(new KeyValuePair<string, int>("καλημέρα", 100_008))
            .Prepend(new KeyValuePair<string, int>("emoji-😀-value", 100_009))
            .ToArray();

        var oracle = new Dictionary<string, int>(StringComparer.Ordinal);
        var chars = new PathCompressedCharIndex();
        var utf8Bytes = new AdaptiveByteRadixIndex();
        var utf16Bytes = new AdaptiveByteRadixIndex();
        var patricia = new PatriciaByteIndex();
        var utf8Facade = new Utf8AdaptiveRadixStringIndex();
        var utf16Facade = new Utf16AdaptiveRadixStringIndex();
        var patriciaFacade = new Utf8PatriciaStringIndex();

        foreach (var entry in entries)
        {
            oracle[entry.Key] = entry.Value;
            Assert(chars.Set(entry.Key, entry.Value), "Character radix rejected a new key.");
            Assert(utf8Bytes.Set(PrototypeKeyCodecs.EncodeUtf8(entry.Key), entry.Value), "UTF-8 radix rejected a new key.");
            Assert(utf16Bytes.Set(PrototypeKeyCodecs.EncodeUtf16BigEndian(entry.Key), entry.Value), "UTF-16 byte radix rejected a new key.");
            Assert(patricia.Set(PrototypeKeyCodecs.EncodeUtf8(entry.Key), entry.Value), "Patricia rejected a new key.");
            Assert(utf8Facade.Set(entry.Key, entry.Value), "UTF-8 facade rejected a new key.");
            Assert(utf16Facade.Set(entry.Key, entry.Value), "UTF-16 facade rejected a new key.");
            Assert(patriciaFacade.Set(entry.Key, entry.Value), "Patricia facade rejected a new key.");
        }

        AssertCounts(oracle.Count, chars.Count, utf8Bytes.Count, utf16Bytes.Count, patricia.Count);
        ValidateStringExact(oracle, chars, utf8Bytes, utf16Bytes, patricia, utf8Facade, utf16Facade, patriciaFacade);
        ValidateStringPrefixes(oracle, chars, utf8Bytes, utf16Bytes, patricia, utf8Facade, utf16Facade, patriciaFacade);

        for (var index = 0; index < entries.Length; index += 137)
        {
            var key = entries[index].Key;
            var replacement = -(index + 1);
            oracle[key] = replacement;
            Assert(!chars.Set(key, replacement), "Character radix treated a replacement as an insertion.");
            Assert(!utf8Bytes.Set(PrototypeKeyCodecs.EncodeUtf8(key), replacement), "UTF-8 radix treated a replacement as an insertion.");
            Assert(!utf16Bytes.Set(PrototypeKeyCodecs.EncodeUtf16BigEndian(key), replacement), "UTF-16 radix treated a replacement as an insertion.");
            Assert(!patricia.Set(PrototypeKeyCodecs.EncodeUtf8(key), replacement), "Patricia treated a replacement as an insertion.");
            Assert(!utf8Facade.Set(key, replacement), "UTF-8 facade treated a replacement as an insertion.");
            Assert(!utf16Facade.Set(key, replacement), "UTF-16 facade treated a replacement as an insertion.");
            Assert(!patriciaFacade.Set(key, replacement), "Patricia facade treated a replacement as an insertion.");
        }

        ValidateStringExact(oracle, chars, utf8Bytes, utf16Bytes, patricia, utf8Facade, utf16Facade, patriciaFacade);

        for (var index = 0; index < entries.Length; index += 5)
        {
            var key = entries[index].Key;
            Assert(oracle.Remove(key), "Oracle removal failed.");
            Assert(chars.Remove(key), "Character radix removal failed.");
            Assert(utf8Bytes.Remove(PrototypeKeyCodecs.EncodeUtf8(key)), "UTF-8 radix removal failed.");
            Assert(utf16Bytes.Remove(PrototypeKeyCodecs.EncodeUtf16BigEndian(key)), "UTF-16 radix removal failed.");
            Assert(patricia.Remove(PrototypeKeyCodecs.EncodeUtf8(key)), "Patricia removal failed.");
            Assert(utf8Facade.Remove(key), "UTF-8 facade removal failed.");
            Assert(utf16Facade.Remove(key), "UTF-16 facade removal failed.");
            Assert(patriciaFacade.Remove(key), "Patricia facade removal failed.");
        }

        AssertCounts(oracle.Count, chars.Count, utf8Bytes.Count, utf16Bytes.Count, patricia.Count);
        ValidateStringExact(oracle, chars, utf8Bytes, utf16Bytes, patricia, utf8Facade, utf16Facade, patriciaFacade);
        ValidateStringPrefixes(oracle, chars, utf8Bytes, utf16Bytes, patricia, utf8Facade, utf16Facade, patriciaFacade);

        var invalidUtf16 = "\uD800";
        Assert(chars.Set(invalidUtf16, 42), "Character radix should preserve an unpaired surrogate.");
        Assert(utf16Facade.Set(invalidUtf16, 42), "UTF-16 byte facade should preserve an unpaired surrogate.");
        AssertThrows<EncoderFallbackException>(() => utf8Facade.Set(invalidUtf16, 42));
        AssertThrows<EncoderFallbackException>(() => patriciaFacade.Set(invalidUtf16, 42));
    }

    private static void ValidateIntegers()
    {
        var values = new HashSet<int>
        {
            int.MinValue,
            int.MinValue + 1,
            -1_000_000,
            -1,
            0,
            1,
            1_000_000,
            int.MaxValue - 1,
            int.MaxValue
        };

        var random = new Random(72_919);
        while (values.Count < 50_000)
        {
            values.Add(random.Next(int.MinValue, int.MaxValue));
        }

        var ordered = values.Order().ToArray();
        var radix = new AdaptiveByteRadixIndex();
        var patricia = new PatriciaByteIndex();
        var oracle = new Dictionary<int, int>(ordered.Length);
        for (var index = 0; index < ordered.Length; index++)
        {
            var key = ordered[index];
            var storedValue = index + 1;
            var encoded = PrototypeKeyCodecs.EncodeInt32(key);
            oracle.Add(key, storedValue);
            Assert(radix.Set(encoded, storedValue), "Integer radix rejected a new key.");
            Assert(patricia.Set(encoded, storedValue), "Integer Patricia rejected a new key.");
        }

        for (var index = 0; index < ordered.Length; index += 37)
        {
            var key = ordered[index];
            var encoded = PrototypeKeyCodecs.EncodeInt32(key);
            Assert(radix.TryGetValue(encoded, out var radixValue) && radixValue == oracle[key], "Integer radix exact mismatch.");
            Assert(patricia.TryGetValue(encoded, out var patriciaValue) && patriciaValue == oracle[key], "Integer Patricia exact mismatch.");
        }

        var encodedOrdered = ordered.Select(PrototypeKeyCodecs.EncodeInt32).ToArray();
        for (var index = 1; index < encodedOrdered.Length; index++)
        {
            Assert(encodedOrdered[index - 1].AsSpan().SequenceCompareTo(encodedOrdered[index]) < 0,
                "Int32 codec does not preserve numeric order.");
        }

        foreach (var prefixLength in new[] { 0, 1, 2, 3, 4 })
        {
            for (var index = 0; index < encodedOrdered.Length; index += 7_919)
            {
                var prefix = encodedOrdered[index].AsSpan(0, prefixLength);
                var expectedCount = 0;
                var expectedSum = 0L;
                for (var candidateIndex = 0; candidateIndex < encodedOrdered.Length; candidateIndex++)
                {
                    if (encodedOrdered[candidateIndex].AsSpan().StartsWith(prefix))
                    {
                        expectedCount++;
                        expectedSum += candidateIndex + 1;
                    }
                }

                Assert(radix.CountByPrefix(prefix) == expectedCount, "Integer radix prefix count mismatch.");
                Assert(patricia.CountByPrefix(prefix) == expectedCount, "Integer Patricia prefix count mismatch.");
                Assert(radix.SumByPrefix(prefix) == expectedSum, "Integer radix prefix sum mismatch.");
                Assert(patricia.SumByPrefix(prefix) == expectedSum, "Integer Patricia prefix sum mismatch.");
            }
        }

        for (var index = 0; index < ordered.Length; index += 7)
        {
            var key = ordered[index];
            var encoded = PrototypeKeyCodecs.EncodeInt32(key);
            Assert(radix.Remove(encoded), "Integer radix removal failed.");
            Assert(patricia.Remove(encoded), "Integer Patricia removal failed.");
        }

        Assert(radix.Count == patricia.Count, "Integer prototype counts differ after removal.");
    }

    private static void ValidateStringExact(
        IReadOnlyDictionary<string, int> oracle,
        PathCompressedCharIndex chars,
        AdaptiveByteRadixIndex utf8Bytes,
        AdaptiveByteRadixIndex utf16Bytes,
        PatriciaByteIndex patricia,
        Utf8AdaptiveRadixStringIndex utf8Facade,
        Utf16AdaptiveRadixStringIndex utf16Facade,
        Utf8PatriciaStringIndex patriciaFacade)
    {
        foreach (var entry in oracle)
        {
            Assert(chars.TryGetValue(entry.Key, out var charValue) && charValue == entry.Value, "Character radix exact mismatch.");
            Assert(utf8Bytes.TryGetValue(PrototypeKeyCodecs.EncodeUtf8(entry.Key), out var utf8Value) && utf8Value == entry.Value, "UTF-8 radix exact mismatch.");
            Assert(utf16Bytes.TryGetValue(PrototypeKeyCodecs.EncodeUtf16BigEndian(entry.Key), out var utf16Value) && utf16Value == entry.Value, "UTF-16 radix exact mismatch.");
            Assert(patricia.TryGetValue(PrototypeKeyCodecs.EncodeUtf8(entry.Key), out var patriciaValue) && patriciaValue == entry.Value, "Patricia exact mismatch.");
            Assert(utf8Facade.TryGetValue(entry.Key, out var utf8FacadeValue) && utf8FacadeValue == entry.Value, "UTF-8 facade exact mismatch.");
            Assert(utf16Facade.TryGetValue(entry.Key, out var utf16FacadeValue) && utf16FacadeValue == entry.Value, "UTF-16 facade exact mismatch.");
            Assert(patriciaFacade.TryGetValue(entry.Key, out var patriciaFacadeValue) && patriciaFacadeValue == entry.Value, "Patricia facade exact mismatch.");
        }

        const string missing = "definitely-missing-key";
        Assert(!chars.TryGetValue(missing, out _), "Character radix returned a missing key.");
        Assert(!utf8Bytes.TryGetValue(PrototypeKeyCodecs.EncodeUtf8(missing), out _), "UTF-8 radix returned a missing key.");
        Assert(!utf16Bytes.TryGetValue(PrototypeKeyCodecs.EncodeUtf16BigEndian(missing), out _), "UTF-16 radix returned a missing key.");
        Assert(!patricia.TryGetValue(PrototypeKeyCodecs.EncodeUtf8(missing), out _), "Patricia returned a missing key.");
    }

    private static void ValidateStringPrefixes(
        IReadOnlyDictionary<string, int> oracle,
        PathCompressedCharIndex chars,
        AdaptiveByteRadixIndex utf8Bytes,
        AdaptiveByteRadixIndex utf16Bytes,
        PatriciaByteIndex patricia,
        Utf8AdaptiveRadixStringIndex utf8Facade,
        Utf16AdaptiveRadixStringIndex utf16Facade,
        Utf8PatriciaStringIndex patriciaFacade)
    {
        var prefixes = new[]
        {
            "",
            "a",
            "ab",
            "abc",
            "customer-000-",
            "customer-0",
            "café",
            "κα",
            "emoji-😀",
            "missing"
        };

        foreach (var prefix in prefixes)
        {
            var matches = oracle.Where(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            var expectedCount = matches.Length;
            var expectedSum = matches.Sum(static entry => (long)entry.Value);
            var utf8Prefix = PrototypeKeyCodecs.EncodeUtf8(prefix);
            var utf16Prefix = PrototypeKeyCodecs.EncodeUtf16BigEndian(prefix);

            Assert(chars.CountByPrefix(prefix) == expectedCount, "Character radix prefix count mismatch.");
            Assert(utf8Bytes.CountByPrefix(utf8Prefix) == expectedCount, "UTF-8 radix prefix count mismatch.");
            Assert(utf16Bytes.CountByPrefix(utf16Prefix) == expectedCount, "UTF-16 radix prefix count mismatch.");
            Assert(patricia.CountByPrefix(utf8Prefix) == expectedCount, "Patricia prefix count mismatch.");
            Assert(utf8Facade.CountByPrefix(prefix) == expectedCount, "UTF-8 facade prefix count mismatch.");
            Assert(utf16Facade.CountByPrefix(prefix) == expectedCount, "UTF-16 facade prefix count mismatch.");
            Assert(patriciaFacade.CountByPrefix(prefix) == expectedCount, "Patricia facade prefix count mismatch.");

            Assert(chars.SumByPrefix(prefix) == expectedSum, "Character radix prefix sum mismatch.");
            Assert(utf8Bytes.SumByPrefix(utf8Prefix) == expectedSum, "UTF-8 radix prefix sum mismatch.");
            Assert(utf16Bytes.SumByPrefix(utf16Prefix) == expectedSum, "UTF-16 radix prefix sum mismatch.");
            Assert(patricia.SumByPrefix(utf8Prefix) == expectedSum, "Patricia prefix sum mismatch.");
            Assert(utf8Facade.SumByPrefix(prefix) == expectedSum, "UTF-8 facade prefix sum mismatch.");
            Assert(utf16Facade.SumByPrefix(prefix) == expectedSum, "UTF-16 facade prefix sum mismatch.");
            Assert(patriciaFacade.SumByPrefix(prefix) == expectedSum, "Patricia facade prefix sum mismatch.");
        }
    }

    private static void AssertCounts(int expected, params int[] actual)
    {
        foreach (var count in actual)
        {
            Assert(count == expected, $"Expected {expected} keys but found {count}.");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void AssertThrows<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }
}
