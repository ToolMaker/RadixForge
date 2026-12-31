// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks.Prototypes;

/// <summary>
/// Benchmark-only ordinal UTF-16 radix tree. Every edge stores a compressed
/// run of UTF-16 code units so the experiment isolates path compression from
/// byte encoding.
/// </summary>
internal sealed class PathCompressedCharIndex
{
    private readonly Node _root = new(string.Empty);

    public int Count => _root.SubtreeCount;

    public bool Set(string key, int value)
        => Set(key.AsSpan(), value);

    public bool Set(ReadOnlySpan<char> key, int value)
        => Insert(_root, key, 0, value);

    public bool TryGetValue(string key, out int value)
        => TryGetValue(key.AsSpan(), out value);

    public bool TryGetValue(ReadOnlySpan<char> key, out int value)
    {
        var node = _root;
        var offset = 0;

        while (offset < key.Length)
        {
            if (!node.TryGetChild(key[offset], out var child))
            {
                value = default;
                return false;
            }

            var segment = child.Segment.AsSpan();
            if (!key[offset..].StartsWith(segment, StringComparison.Ordinal))
            {
                value = default;
                return false;
            }

            offset += segment.Length;
            node = child;
        }

        if (!node.HasValue)
        {
            value = default;
            return false;
        }

        value = node.Value;
        return true;
    }

    public bool Remove(string key)
        => Remove(key.AsSpan());

    public bool Remove(ReadOnlySpan<char> key)
        => Remove(_root, key, 0);

    public int CountByPrefix(string prefix)
        => CountByPrefix(prefix.AsSpan());

    public int CountByPrefix(ReadOnlySpan<char> prefix)
        => FindPrefixSubtree(prefix)?.SubtreeCount ?? 0;

    public long SumByPrefix(string prefix)
        => SumByPrefix(prefix.AsSpan());

    public long SumByPrefix(ReadOnlySpan<char> prefix)
        => FindPrefixSubtree(prefix)?.SumSubtree() ?? 0;

    private static bool Insert(Node node, ReadOnlySpan<char> key, int offset, int value)
    {
        if (offset == key.Length)
        {
            if (node.HasValue)
            {
                node.Value = value;
                return false;
            }

            node.HasValue = true;
            node.Value = value;
            node.SubtreeCount++;
            return true;
        }

        if (!node.TryGetChild(key[offset], out var child, out var childIndex))
        {
            node.AddChild(
                key[offset],
                new Node(key[offset..].ToString())
                {
                    HasValue = true,
                    Value = value,
                    SubtreeCount = 1
                });
            node.SubtreeCount++;
            return true;
        }

        var remaining = key[offset..];
        var segment = child.Segment.AsSpan();
        var commonLength = remaining.CommonPrefixLength(segment);

        if (commonLength == segment.Length)
        {
            var added = Insert(child, key, offset + commonLength, value);
            if (added)
            {
                node.SubtreeCount++;
            }

            return added;
        }

        var branch = new Node(child.Segment[..commonLength]);
        child.Segment = child.Segment[commonLength..];
        branch.AddChild(child.Segment[0], child);
        branch.SubtreeCount = child.SubtreeCount;

        var nextOffset = offset + commonLength;
        if (nextOffset == key.Length)
        {
            branch.HasValue = true;
            branch.Value = value;
            branch.SubtreeCount++;
        }
        else
        {
            var leaf = new Node(key[nextOffset..].ToString())
            {
                HasValue = true,
                Value = value,
                SubtreeCount = 1
            };
            branch.AddChild(leaf.Segment[0], leaf);
            branch.SubtreeCount++;
        }

        node.ReplaceChild(childIndex, branch);
        node.SubtreeCount++;
        return true;
    }

    private static bool Remove(Node node, ReadOnlySpan<char> key, int offset)
    {
        if (offset == key.Length)
        {
            if (!node.HasValue)
            {
                return false;
            }

            node.HasValue = false;
            node.Value = default;
            node.SubtreeCount--;
            return true;
        }

        if (!node.TryGetChild(key[offset], out var child, out var childIndex))
        {
            return false;
        }

        var segment = child.Segment.AsSpan();
        if (!key[offset..].StartsWith(segment, StringComparison.Ordinal)
            || !Remove(child, key, offset + segment.Length))
        {
            return false;
        }

        node.SubtreeCount--;
        if (child.SubtreeCount == 0)
        {
            node.RemoveChild(childIndex);
        }
        else if (!child.HasValue && child.ChildCount == 1)
        {
            var grandchild = child.GetOnlyChild();
            grandchild.Segment = string.Concat(child.Segment, grandchild.Segment);
            node.ReplaceChild(childIndex, grandchild);
        }

        return true;
    }

    private Node? FindPrefixSubtree(ReadOnlySpan<char> prefix)
    {
        var node = _root;
        var offset = 0;

        while (offset < prefix.Length)
        {
            if (!node.TryGetChild(prefix[offset], out var child))
            {
                return null;
            }

            var remaining = prefix[offset..];
            var segment = child.Segment.AsSpan();
            var commonLength = remaining.CommonPrefixLength(segment);
            if (commonLength == remaining.Length)
            {
                return child;
            }

            if (commonLength != segment.Length)
            {
                return null;
            }

            offset += commonLength;
            node = child;
        }

        return node;
    }

    private sealed class Node(string segment)
    {
        private CharChildren? _children;

        public int ChildCount => _children?.Count ?? 0;

        public bool HasValue { get; set; }

        public string Segment { get; set; } = segment;

        public int SubtreeCount { get; set; }

        public int Value { get; set; }

        public void AddChild(char key, Node node)
            => (_children ??= new CharChildren()).Add(key, node);

        public Node GetOnlyChild()
            => _children!.GetOnlyChild();

        public void RemoveChild(int index)
            => _children!.RemoveAt(index);

        public void ReplaceChild(int index, Node node)
            => _children!.ReplaceAt(index, node);

        public bool TryGetChild(char key, out Node node)
        {
            if (_children is not null)
            {
                return _children.TryGetValue(key, out node);
            }

            node = null!;
            return false;
        }

        public bool TryGetChild(char key, out Node node, out int index)
        {
            if (_children is not null)
            {
                return _children.TryGetValue(key, out node, out index);
            }

            node = null!;
            index = -1;
            return false;
        }

        public long SumSubtree()
        {
            var sum = HasValue ? Value : 0L;
            return sum + (_children?.SumSubtrees() ?? 0);
        }
    }

    private sealed class CharChildren
    {
        private char[] _keys = [];
        private Node[] _nodes = [];

        public int Count { get; private set; }

        public void Add(char key, Node node)
        {
            var index = Find(key);
            if (index >= 0)
            {
                throw new InvalidOperationException("A child already exists for the character.");
            }

            index = ~index;
            EnsureCapacity(Count + 1);
            if (index < Count)
            {
                Array.Copy(_keys, index, _keys, index + 1, Count - index);
                Array.Copy(_nodes, index, _nodes, index + 1, Count - index);
            }

            _keys[index] = key;
            _nodes[index] = node;
            Count++;
        }

        public Node GetOnlyChild()
        {
            if (Count != 1)
            {
                throw new InvalidOperationException("The node does not have exactly one child.");
            }

            return _nodes[0];
        }

        public void RemoveAt(int index)
        {
            Count--;
            if (index < Count)
            {
                Array.Copy(_keys, index + 1, _keys, index, Count - index);
                Array.Copy(_nodes, index + 1, _nodes, index, Count - index);
            }

            _keys[Count] = default;
            _nodes[Count] = null!;
        }

        public void ReplaceAt(int index, Node node)
            => _nodes[index] = node;

        public long SumSubtrees()
        {
            var sum = 0L;
            for (var index = 0; index < Count; index++)
            {
                sum += _nodes[index].SumSubtree();
            }

            return sum;
        }

        public bool TryGetValue(char key, out Node node)
            => TryGetValue(key, out node, out _);

        public bool TryGetValue(char key, out Node node, out int index)
        {
            index = Find(key);
            if (index < 0)
            {
                node = null!;
                return false;
            }

            node = _nodes[index];
            return true;
        }

        private void EnsureCapacity(int capacity)
        {
            if (_keys.Length >= capacity)
            {
                return;
            }

            var nextCapacity = _keys.Length == 0 ? 4 : _keys.Length * 2;
            Array.Resize(ref _keys, nextCapacity);
            Array.Resize(ref _nodes, nextCapacity);
        }

        private int Find(char key)
        {
            var low = 0;
            var high = Count - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) >> 1);
                var comparison = _keys[middle] - key;
                if (comparison == 0)
                {
                    return middle;
                }

                if (comparison < 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            return ~low;
        }
    }
}
