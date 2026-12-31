// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge;

/// <summary>
/// Encodes keys into a deterministic byte sequence consumed by a
/// <see cref="RadixIndex{TKey,TItem}" />.
/// </summary>
/// <remarks>
/// Equal keys must produce identical bytes. To use prefix operations, the codec
/// must also preserve the prefix relationship relevant to the caller. To use range
/// operations, lexicographically comparing encoded bytes must produce the desired
/// key ordering. Codecs are shared by concurrent operations and must therefore be
/// thread-safe.
/// </remarks>
/// <typeparam name="TKey">The source key type.</typeparam>
public interface IRadixKeyCodec<in TKey>
{
    /// <summary>
    /// Gets the exact number of bytes written by <see cref="Encode" /> for
    /// <paramref name="key" />.
    /// </summary>
    int GetEncodedLength(TKey key);

    /// <summary>
    /// Encodes <paramref name="key" /> into <paramref name="destination" />.
    /// </summary>
    /// <returns>The number of bytes written.</returns>
    int Encode(TKey key, Span<byte> destination);
}
