// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace RadixForge;

#pragma warning disable CA1720 // Codec property names intentionally mirror CLR key types.

/// <summary>
/// Provides canonical, allocation-free codecs for common radix key types.
/// </summary>
/// <remarks>
/// Integer codecs flip the signed sign bit where necessary and write the result
/// most-significant byte first. Lexicographic byte ordering therefore matches the
/// natural ordering of the encoded integer type.
/// </remarks>
public static class RadixKeyCodecs
{
    /// <summary>
    /// Gets a UTF-16 big-endian string codec that exactly preserves
    /// <see cref="StringComparison.Ordinal" /> equality, ordering, and prefixes.
    /// </summary>
    public static IRadixKeyCodec<string> Utf16Ordinal { get; }
        = new Utf16StringCodec(StringComparison.Ordinal);

    /// <summary>
    /// Gets a UTF-16 big-endian string codec using runtime-compatible ordinal
    /// ignore-case folding.
    /// </summary>
    public static IRadixKeyCodec<string> Utf16OrdinalIgnoreCase { get; }
        = new Utf16StringCodec(StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a codec that preserves byte arrays unchanged.</summary>
    public static IRadixKeyCodec<byte[]> ByteArray { get; } = new ByteArrayCodec();

    /// <summary>Gets a codec that preserves byte memory unchanged.</summary>
    public static IRadixKeyCodec<ReadOnlyMemory<byte>> ByteMemory { get; }
        = new ByteMemoryCodec();

    /// <summary>Gets the canonical codec for <see cref="byte" /> keys.</summary>
    public static IRadixKeyCodec<byte> Byte { get; } = new ByteCodec();

    /// <summary>Gets the order-preserving codec for <see cref="sbyte" /> keys.</summary>
    public static IRadixKeyCodec<sbyte> SByte { get; } = new SByteCodec();

    /// <summary>Gets the order-preserving codec for <see cref="char" /> keys.</summary>
    public static IRadixKeyCodec<char> Char { get; } = new CharCodec();

    /// <summary>Gets the order-preserving codec for <see cref="short" /> keys.</summary>
    public static IRadixKeyCodec<short> Int16 { get; } = new Int16Codec();

    /// <summary>Gets the order-preserving codec for <see cref="ushort" /> keys.</summary>
    public static IRadixKeyCodec<ushort> UInt16 { get; } = new UInt16Codec();

    /// <summary>Gets the order-preserving codec for <see cref="int" /> keys.</summary>
    public static IRadixKeyCodec<int> Int32 { get; } = new Int32Codec();

    /// <summary>Gets the order-preserving codec for <see cref="uint" /> keys.</summary>
    public static IRadixKeyCodec<uint> UInt32 { get; } = new UInt32Codec();

    /// <summary>Gets the order-preserving codec for <see cref="long" /> keys.</summary>
    public static IRadixKeyCodec<long> Int64 { get; } = new Int64Codec();

    /// <summary>Gets the order-preserving codec for <see cref="ulong" /> keys.</summary>
    public static IRadixKeyCodec<ulong> UInt64 { get; } = new UInt64Codec();

    private sealed class Utf16StringCodec(StringComparison comparison) : IRadixKeyCodec<string>
    {
        public int GetEncodedLength(string key)
        {
            ArgumentNullException.ThrowIfNull(key);
            return checked(key.Length * sizeof(char));
        }

        public int Encode(string key, Span<byte> destination)
        {
            ArgumentNullException.ThrowIfNull(key);
            var requiredLength = checked(key.Length * sizeof(char));
            if (destination.Length < requiredLength)
            {
                throw new ArgumentException("The destination is too short.", nameof(destination));
            }

            ReadOnlySpan<char> normalized = key;
            if (comparison == StringComparison.OrdinalIgnoreCase)
            {
                // Folding preserves UTF-16 length. Use the destination itself
                // as scratch, then convert the code units to big endian in place.
                var units = MemoryMarshal.Cast<byte, char>(destination[..requiredLength]);
                OrdinalStringKeyNormalizer.NormalizeInto(key, units);
                normalized = units;
            }

            // Work on raw code units, including unpaired surrogates. The span overload
            // can swap many units at once without allocating a temporary buffer.
            if (normalized.Length < 8)
            {
                for (var i = 0; i < normalized.Length; i++)
                {
                    var unit = normalized[i];
                    destination[i * 2] = (byte)(unit >> 8);
                    destination[(i * 2) + 1] = (byte)unit;
                }
            }
            else if (BitConverter.IsLittleEndian)
            {
                BinaryPrimitives.ReverseEndianness(
                    MemoryMarshal.Cast<char, ushort>(normalized),
                    MemoryMarshal.Cast<byte, ushort>(destination[..requiredLength]));
            }
            else
            {
                MemoryMarshal.AsBytes(normalized).CopyTo(destination);
            }

            return requiredLength;
        }
    }

    private sealed class ByteArrayCodec : IRadixKeyCodec<byte[]>
    {
        public int GetEncodedLength(byte[] key)
        {
            ArgumentNullException.ThrowIfNull(key);
            return key.Length;
        }

        public int Encode(byte[] key, Span<byte> destination)
        {
            ArgumentNullException.ThrowIfNull(key);
            key.CopyTo(destination);
            return key.Length;
        }
    }

    private sealed class ByteMemoryCodec : IRadixKeyCodec<ReadOnlyMemory<byte>>
    {
        public int GetEncodedLength(ReadOnlyMemory<byte> key) => key.Length;

        public int Encode(ReadOnlyMemory<byte> key, Span<byte> destination)
        {
            key.Span.CopyTo(destination);
            return key.Length;
        }
    }

    private sealed class ByteCodec : IRadixKeyCodec<byte>
    {
        public int GetEncodedLength(byte key) => sizeof(byte);

        public int Encode(byte key, Span<byte> destination)
        {
            destination[0] = key;
            return sizeof(byte);
        }
    }

    private sealed class SByteCodec : IRadixKeyCodec<sbyte>
    {
        public int GetEncodedLength(sbyte key) => sizeof(sbyte);

        public int Encode(sbyte key, Span<byte> destination)
        {
            destination[0] = unchecked((byte)(key ^ sbyte.MinValue));
            return sizeof(sbyte);
        }
    }

    private sealed class CharCodec : IRadixKeyCodec<char>
    {
        public int GetEncodedLength(char key) => sizeof(char);

        public int Encode(char key, Span<byte> destination)
        {
            BinaryPrimitives.WriteUInt16BigEndian(destination, key);
            return sizeof(char);
        }
    }

    private sealed class Int16Codec : IRadixKeyCodec<short>
    {
        public int GetEncodedLength(short key) => sizeof(short);

        public int Encode(short key, Span<byte> destination)
        {
            BinaryPrimitives.WriteUInt16BigEndian(
                destination,
                unchecked((ushort)(key ^ short.MinValue)));
            return sizeof(short);
        }
    }

    private sealed class UInt16Codec : IRadixKeyCodec<ushort>
    {
        public int GetEncodedLength(ushort key) => sizeof(ushort);

        public int Encode(ushort key, Span<byte> destination)
        {
            BinaryPrimitives.WriteUInt16BigEndian(destination, key);
            return sizeof(ushort);
        }
    }

    private sealed class Int32Codec : IRadixKeyCodec<int>
    {
        public int GetEncodedLength(int key) => sizeof(int);

        public int Encode(int key, Span<byte> destination)
        {
            BinaryPrimitives.WriteUInt32BigEndian(
                destination,
                unchecked((uint)(key ^ int.MinValue)));
            return sizeof(int);
        }
    }

    private sealed class UInt32Codec : IRadixKeyCodec<uint>
    {
        public int GetEncodedLength(uint key) => sizeof(uint);

        public int Encode(uint key, Span<byte> destination)
        {
            BinaryPrimitives.WriteUInt32BigEndian(destination, key);
            return sizeof(uint);
        }
    }

    private sealed class Int64Codec : IRadixKeyCodec<long>
    {
        public int GetEncodedLength(long key) => sizeof(long);

        public int Encode(long key, Span<byte> destination)
        {
            BinaryPrimitives.WriteUInt64BigEndian(
                destination,
                unchecked((ulong)(key ^ long.MinValue)));
            return sizeof(long);
        }
    }

    private sealed class UInt64Codec : IRadixKeyCodec<ulong>
    {
        public int GetEncodedLength(ulong key) => sizeof(ulong);

        public int Encode(ulong key, Span<byte> destination)
        {
            BinaryPrimitives.WriteUInt64BigEndian(destination, key);
            return sizeof(ulong);
        }
    }
}

#pragma warning restore CA1720
