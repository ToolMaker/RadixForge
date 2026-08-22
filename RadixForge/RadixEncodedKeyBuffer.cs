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
        var length = codec.GetEncodedLength(key);
        if (length < 0)
        {
            throw new InvalidOperationException("The key codec returned a negative encoded length.");
        }

        _rented = null;
        var destination = length <= stackBuffer.Length
            ? stackBuffer[..length]
            : (_rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);

        try
        {
            var written = codec.Encode(key, destination);
            if (written != length)
            {
                throw new InvalidOperationException(
                    "The key codec did not write the exact length returned by GetEncodedLength.");
            }

            Bytes = destination;
        }
        catch
        {
            if (_rented is not null)
            {
                ArrayPool<byte>.Shared.Return(_rented);
                _rented = null;
            }

            throw;
        }
    }

    public readonly ReadOnlySpan<byte> Bytes { get; }

    public void Dispose()
    {
        if (_rented is not null)
        {
            ArrayPool<byte>.Shared.Return(_rented);
            _rented = null;
        }
    }
}
