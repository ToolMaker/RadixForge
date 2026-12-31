// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Buffers;

namespace RadixForge;

internal ref struct RadixEncodedKeyBuffer<TKey>
{
    private byte[]? _rented;

    public RadixEncodedKeyBuffer(
        IRadixKeyCodec<TKey> codec,
        TKey key,
        Span<byte> stackBuffer)
    {
        var length = GetLength(codec, key);
        _rented = null;
        var destination = length <= stackBuffer.Length
            ? stackBuffer[..length]
            : (_rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);

        try
        {
            EncodeExactly(codec, key, destination);
            Bytes = destination;
        }
        catch
        {
            if (_rented is not null)
            {
                // A failing codec may have touched any part of its supplied destination.
                destination.Clear();
                ArrayPool<byte>.Shared.Return(_rented);
                _rented = null;
            }

            throw;
        }
    }

    public readonly ReadOnlySpan<byte> Bytes { get; }

    public static int GetLength(IRadixKeyCodec<TKey> codec, TKey key)
    {
        var length = codec.GetEncodedLength(key);
        if (length < 0)
        {
            throw new InvalidOperationException("The key codec returned a negative encoded length.");
        }

        return length;
    }

    public static void EncodeExactly(IRadixKeyCodec<TKey> codec, TKey key, Span<byte> destination)
    {
        if (codec.Encode(key, destination) != destination.Length)
        {
            throw new InvalidOperationException(
                "The key codec did not write the exact length returned by GetEncodedLength.");
        }
    }

    public void Dispose()
    {
        if (_rented is not null)
        {
            _rented.AsSpan(0, Bytes.Length).Clear();
            ArrayPool<byte>.Shared.Return(_rented);
            _rented = null;
        }
    }
}

// The batch must be fully encoded before taking the write lock. Use separate
// blocks so aggregate key bytes are never limited by one array or one offset.
internal ref struct RadixBatchKeyBuffer
{
    private const int BlockLimit = 64 * 1024;
    private List<byte[]>? _fullBlocks;
    private byte[]? _current;
    private int _used;

    public Memory<byte> Allocate(int length)
    {
        if (length == 0)
        {
            return Memory<byte>.Empty;
        }

        if (length > BlockLimit)
        {
            return GC.AllocateUninitializedArray<byte>(length);
        }

        if (_current is null || length > _current.Length - _used)
        {
            var capacity = Math.Max(length, 1024);
            if (_current is not null)
            {
                capacity = Math.Max(capacity, Math.Min(BlockLimit, _current.Length * 2));
                (_fullBlocks ??= []).Add(_current);
                _current = null;
            }

            _current = ArrayPool<byte>.Shared.Rent(capacity);
            _used = 0;
        }

        var key = _current.AsMemory(_used, length);
        _used += length;
        return key;
    }

    public void Dispose()
    {
        if (_current is not null)
        {
            ArrayPool<byte>.Shared.Return(_current, clearArray: true);
            _current = null;
        }

        if (_fullBlocks is not null)
        {
            foreach (var block in _fullBlocks)
            {
                ArrayPool<byte>.Shared.Return(block, clearArray: true);
            }

            _fullBlocks = null;
        }
    }
}
