// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Numerics;

namespace RadixForge.Benchmarks.Prototypes;

/// <summary>
/// Benchmark-only binary Patricia tree over byte keys. Bytes are viewed as
/// nine-bit symbols (a one marker followed by eight data bits), followed by a
/// zero terminator. This keeps variable-length keys prefix-free without
/// reserving any byte value.
/// </summary>
internal sealed class PatriciaByteIndex
{
    private Node? _root;

    public int Count => _root?.SubtreeCount ?? 0;

    public bool Set(ReadOnlySpan<byte> key, int value)
    {
        if (_root is null)
        {
            _root = Node.CreateLeaf(key, value);
            return true;
        }

        var existingLeaf = FindLeaf(_root, key);
        if (key.SequenceEqual(existingLeaf.Key))
        {
            existingLeaf.Value = value;
            return false;
        }

        var criticalBit = FindFirstDifferentBit(key, existingLeaf.Key);
        var newLeaf = Node.CreateLeaf(key, value);
        _root = Insert(_root, key, criticalBit, newLeaf);
        return true;
    }

    public bool TryGetValue(ReadOnlySpan<byte> key, out int value)
    {
        if (_root is null)
        {
            value = default;
            return false;
        }

        var leaf = FindLeaf(_root, key);
        if (!key.SequenceEqual(leaf.Key))
        {
            value = default;
            return false;
        }

        value = leaf.Value;
        return true;
    }

    public bool Remove(ReadOnlySpan<byte> key)
    {
        _root = Remove(_root, key, out var removed);
        return removed;
    }

    public int CountByPrefix(ReadOnlySpan<byte> prefix)
        => FindPrefixSubtree(prefix)?.SubtreeCount ?? 0;

    public long SumByPrefix(ReadOnlySpan<byte> prefix)
        => FindPrefixSubtree(prefix)?.SumLeaves() ?? 0;

    private static Node FindLeaf(Node node, ReadOnlySpan<byte> key)
    {
        while (!node.IsLeaf)
        {
            node = GetBit(key, node.CriticalBit) == 0
                ? node.Left!
                : node.Right!;
        }

        return node;
    }

    private Node? FindPrefixSubtree(ReadOnlySpan<byte> prefix)
    {
        var node = _root;
        if (node is null)
        {
            return null;
        }

        var prefixBitLength = checked(prefix.Length * 9);
        while (!node.IsLeaf && node.CriticalBit < prefixBitLength)
        {
            node = GetBit(prefix, node.CriticalBit) == 0
                ? node.Left!
                : node.Right!;
        }

        var representative = node.GetAnyLeaf();
        return representative.Key.AsSpan().StartsWith(prefix) ? node : null;
    }

    private static int FindFirstDifferentBit(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        var commonBytes = first.CommonPrefixLength(second);
        if (commonBytes == first.Length || commonBytes == second.Length)
        {
            return checked(commonBytes * 9);
        }

        var difference = (uint)(first[commonBytes] ^ second[commonBytes]);
        var leadingZerosInByte = BitOperations.LeadingZeroCount(difference) - 24;
        return checked((commonBytes * 9) + 1 + leadingZerosInByte);
    }

    private static int GetBit(ReadOnlySpan<byte> key, int bitIndex)
    {
        var symbolIndex = bitIndex / 9;
        if ((uint)symbolIndex >= (uint)key.Length)
        {
            return 0;
        }

        var bitWithinSymbol = bitIndex - (symbolIndex * 9);
        if (bitWithinSymbol == 0)
        {
            return 1;
        }

        return (key[symbolIndex] >> (8 - bitWithinSymbol)) & 1;
    }

    private static Node Insert(Node node, ReadOnlySpan<byte> key, int criticalBit, Node newLeaf)
    {
        if (node.IsLeaf || node.CriticalBit >= criticalBit)
        {
            return GetBit(key, criticalBit) == 0
                ? Node.CreateBranch(criticalBit, newLeaf, node)
                : Node.CreateBranch(criticalBit, node, newLeaf);
        }

        if (GetBit(key, node.CriticalBit) == 0)
        {
            node.Left = Insert(node.Left!, key, criticalBit, newLeaf);
        }
        else
        {
            node.Right = Insert(node.Right!, key, criticalBit, newLeaf);
        }

        node.SubtreeCount = node.Left!.SubtreeCount + node.Right!.SubtreeCount;
        return node;
    }

    private static Node? Remove(Node? node, ReadOnlySpan<byte> key, out bool removed)
    {
        if (node is null)
        {
            removed = false;
            return null;
        }

        if (node.IsLeaf)
        {
            removed = key.SequenceEqual(node.Key);
            return removed ? null : node;
        }

        if (GetBit(key, node.CriticalBit) == 0)
        {
            node.Left = Remove(node.Left, key, out removed);
            if (!removed)
            {
                return node;
            }

            if (node.Left is null)
            {
                return node.Right;
            }
        }
        else
        {
            node.Right = Remove(node.Right, key, out removed);
            if (!removed)
            {
                return node;
            }

            if (node.Right is null)
            {
                return node.Left;
            }
        }

        node.SubtreeCount = node.Left!.SubtreeCount + node.Right!.SubtreeCount;
        return node;
    }

    private sealed class Node
    {
        private Node()
        {
        }

        public int CriticalBit { get; private init; }

        public bool IsLeaf => Key is not null;

        public byte[]? Key { get; private init; }

        public Node? Left { get; set; }

        public Node? Right { get; set; }

        public int SubtreeCount { get; set; }

        public int Value { get; set; }

        public static Node CreateBranch(int criticalBit, Node left, Node right)
            => new()
            {
                CriticalBit = criticalBit,
                Left = left,
                Right = right,
                SubtreeCount = left.SubtreeCount + right.SubtreeCount
            };

        public static Node CreateLeaf(ReadOnlySpan<byte> key, int value)
            => new()
            {
                Key = key.ToArray(),
                Value = value,
                SubtreeCount = 1
            };

        public Node GetAnyLeaf()
        {
            var node = this;
            while (!node.IsLeaf)
            {
                node = node.Left!;
            }

            return node;
        }

        public long SumLeaves()
        {
            if (IsLeaf)
            {
                return Value;
            }

            return Left!.SumLeaves() + Right!.SumLeaves();
        }
    }
}
