// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace RadixForge.Benchmarks.Prototypes;

internal static class PrototypeKeyCodecs
{
    internal static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public static byte[] EncodeInt32(int value)
    {
        var result = new byte[sizeof(int)];
        BinaryPrimitives.WriteUInt32BigEndian(result, unchecked((uint)(value ^ int.MinValue)));
        return result;
    }

    public static byte[] EncodeUInt32(uint value)
    {
        var result = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(result, value);
        return result;
    }

    public static byte[] EncodeUtf16BigEndian(string value)
    {
        var result = GC.AllocateUninitializedArray<byte>(checked(value.Length * sizeof(char)));
        EncodeUtf16BigEndian(value, result);
        return result;
    }

    public static int EncodeUtf16BigEndian(ReadOnlySpan<char> value, Span<byte> destination)
    {
        var requiredLength = checked(value.Length * sizeof(char));
        if (destination.Length < requiredLength)
        {
            throw new ArgumentException("The destination is too short.", nameof(destination));
        }

        for (var index = 0; index < value.Length; index++)
        {
            var codeUnit = value[index];
            destination[index * 2] = (byte)(codeUnit >> 8);
            destination[(index * 2) + 1] = (byte)codeUnit;
        }

        return requiredLength;
    }

    public static byte[] EncodeUtf8(string value)
    {
        var result = GC.AllocateUninitializedArray<byte>(StrictUtf8.GetByteCount(value));
        StrictUtf8.GetBytes(value, result);
        return result;
    }
}

internal sealed class Utf8AdaptiveRadixStringIndex
{
    private const int StackBufferLimit = 256;
    private readonly AdaptiveByteRadixIndex _index;

    public Utf8AdaptiveRadixStringIndex(AdaptiveByteRadixIndex? index = null)
    {
        _index = index ?? new AdaptiveByteRadixIndex();
    }

    public int Count => _index.Count;

    public bool Set(string key, int value)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(key.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(key, buffer);
            return _index.Set(buffer[..written], value);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public bool TryGetValue(string key, out int value)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(key.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(key, buffer);
            return _index.TryGetValue(buffer[..written], out value);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public bool Remove(string key)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(key.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(key, buffer);
            return _index.Remove(buffer[..written]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public int CountByPrefix(string prefix)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(prefix.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(prefix, buffer);
            return _index.CountByPrefix(buffer[..written]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public long SumByPrefix(string prefix)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(prefix.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(prefix, buffer);
            return _index.SumByPrefix(buffer[..written]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }
}

internal sealed class Utf16AdaptiveRadixStringIndex
{
    private const int StackBufferLimit = 256;
    private readonly AdaptiveByteRadixIndex _index;

    public Utf16AdaptiveRadixStringIndex(AdaptiveByteRadixIndex? index = null)
    {
        _index = index ?? new AdaptiveByteRadixIndex();
    }

    public int Count => _index.Count;

    public bool Set(string key, int value)
    {
        var requiredLength = checked(key.Length * sizeof(char));
        byte[]? rented = null;
        Span<byte> buffer = requiredLength <= StackBufferLimit
            ? stackalloc byte[requiredLength]
            : (rented = ArrayPool<byte>.Shared.Rent(requiredLength));

        try
        {
            PrototypeKeyCodecs.EncodeUtf16BigEndian(key, buffer);
            return _index.Set(buffer[..requiredLength], value);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public bool TryGetValue(string key, out int value)
    {
        var requiredLength = checked(key.Length * sizeof(char));
        byte[]? rented = null;
        Span<byte> buffer = requiredLength <= StackBufferLimit
            ? stackalloc byte[requiredLength]
            : (rented = ArrayPool<byte>.Shared.Rent(requiredLength));

        try
        {
            PrototypeKeyCodecs.EncodeUtf16BigEndian(key, buffer);
            return _index.TryGetValue(buffer[..requiredLength], out value);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public bool Remove(string key)
    {
        var requiredLength = checked(key.Length * sizeof(char));
        byte[]? rented = null;
        Span<byte> buffer = requiredLength <= StackBufferLimit
            ? stackalloc byte[requiredLength]
            : (rented = ArrayPool<byte>.Shared.Rent(requiredLength));

        try
        {
            PrototypeKeyCodecs.EncodeUtf16BigEndian(key, buffer);
            return _index.Remove(buffer[..requiredLength]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public int CountByPrefix(string prefix)
    {
        var requiredLength = checked(prefix.Length * sizeof(char));
        byte[]? rented = null;
        Span<byte> buffer = requiredLength <= StackBufferLimit
            ? stackalloc byte[requiredLength]
            : (rented = ArrayPool<byte>.Shared.Rent(requiredLength));

        try
        {
            PrototypeKeyCodecs.EncodeUtf16BigEndian(prefix, buffer);
            return _index.CountByPrefix(buffer[..requiredLength]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public long SumByPrefix(string prefix)
    {
        var requiredLength = checked(prefix.Length * sizeof(char));
        byte[]? rented = null;
        Span<byte> buffer = requiredLength <= StackBufferLimit
            ? stackalloc byte[requiredLength]
            : (rented = ArrayPool<byte>.Shared.Rent(requiredLength));

        try
        {
            PrototypeKeyCodecs.EncodeUtf16BigEndian(prefix, buffer);
            return _index.SumByPrefix(buffer[..requiredLength]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }
}

internal sealed class Utf8PatriciaStringIndex
{
    private const int StackBufferLimit = 256;
    private readonly PatriciaByteIndex _index;

    public Utf8PatriciaStringIndex(PatriciaByteIndex? index = null)
    {
        _index = index ?? new PatriciaByteIndex();
    }

    public int Count => _index.Count;

    public bool Set(string key, int value)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(key.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(key, buffer);
            return _index.Set(buffer[..written], value);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public bool TryGetValue(string key, out int value)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(key.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(key, buffer);
            return _index.TryGetValue(buffer[..written], out value);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public bool Remove(string key)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(key.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(key, buffer);
            return _index.Remove(buffer[..written]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public int CountByPrefix(string prefix)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(prefix.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(prefix, buffer);
            return _index.CountByPrefix(buffer[..written]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public long SumByPrefix(string prefix)
    {
        var maximumLength = PrototypeKeyCodecs.StrictUtf8.GetMaxByteCount(prefix.Length);
        byte[]? rented = null;
        Span<byte> buffer = maximumLength <= StackBufferLimit
            ? stackalloc byte[maximumLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maximumLength));

        try
        {
            var written = PrototypeKeyCodecs.StrictUtf8.GetBytes(prefix, buffer);
            return _index.SumByPrefix(buffer[..written]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }
}
