// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks.Prototypes;

/// <summary>
/// Benchmark-only path-compressed adaptive radix tree over canonical bytes.
/// Child storage grows through Node4, Node16, Node48, and Node256 shapes.
/// </summary>
internal sealed class AdaptiveByteRadixIndex
{
    private readonly Node _root = new([]);

    public int Count => _root.SubtreeCount;

    public bool Set(ReadOnlySpan<byte> key, int value)
        => Insert(_root, key, 0, value);

    public bool TryGetValue(ReadOnlySpan<byte> key, out int value)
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
            if (!key[offset..].StartsWith(segment))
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

    public bool Remove(ReadOnlySpan<byte> key)
        => Remove(_root, key, 0);

    public int CountByPrefix(ReadOnlySpan<byte> prefix)
        => FindPrefixSubtree(prefix)?.SubtreeCount ?? 0;

    public long SumByPrefix(ReadOnlySpan<byte> prefix)
        => FindPrefixSubtree(prefix)?.SumSubtree() ?? 0;

    private static bool Insert(Node node, ReadOnlySpan<byte> key, int offset, int value)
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

        if (!node.TryGetChild(key[offset], out var child))
        {
            node.AddChild(
                key[offset],
                new Node(key[offset..].ToArray())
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

        var originalFirstByte = child.Segment[0];
        var branch = new Node(child.Segment.AsSpan(0, commonLength).ToArray());
        child.Segment = child.Segment.AsSpan(commonLength).ToArray();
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
            var leaf = new Node(key[nextOffset..].ToArray())
            {
                HasValue = true,
                Value = value,
                SubtreeCount = 1
            };
            branch.AddChild(leaf.Segment[0], leaf);
            branch.SubtreeCount++;
        }

        node.ReplaceChild(originalFirstByte, branch);
        node.SubtreeCount++;
        return true;
    }

    private static bool Remove(Node node, ReadOnlySpan<byte> key, int offset)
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

        var childKey = key[offset];
        if (!node.TryGetChild(childKey, out var child))
        {
            return false;
        }

        var segment = child.Segment.AsSpan();
        if (!key[offset..].StartsWith(segment)
            || !Remove(child, key, offset + segment.Length))
        {
            return false;
        }

        node.SubtreeCount--;
        if (child.SubtreeCount == 0)
        {
            node.RemoveChild(childKey);
        }
        else if (!child.HasValue && child.ChildCount == 1)
        {
            var grandchild = child.GetOnlyChild();
            grandchild.Segment = Concat(child.Segment, grandchild.Segment);
            node.ReplaceChild(childKey, grandchild);
        }

        return true;
    }

    private Node? FindPrefixSubtree(ReadOnlySpan<byte> prefix)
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

    private static byte[] Concat(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        var result = GC.AllocateUninitializedArray<byte>(first.Length + second.Length);
        first.CopyTo(result);
        second.CopyTo(result.AsSpan(first.Length));
        return result;
    }

    private sealed class Node(byte[] segment)
    {
        private AdaptiveByteChildren? _children;

        public int ChildCount => _children?.Count ?? 0;

        public bool HasValue { get; set; }

        public byte[] Segment { get; set; } = segment;

        public int SubtreeCount { get; set; }

        public int Value { get; set; }

        public void AddChild(byte key, Node node)
            => (_children ??= new AdaptiveByteChildren()).Add(key, node);

        public Node GetOnlyChild()
            => _children!.GetOnlyChild();

        public void RemoveChild(byte key)
            => _children!.Remove(key);

        public void ReplaceChild(byte key, Node node)
            => _children!.Replace(key, node);

        public bool TryGetChild(byte key, out Node node)
        {
            if (_children is not null)
            {
                return _children.TryGetValue(key, out node);
            }

            node = null!;
            return false;
        }

        public long SumSubtree()
        {
            var sum = HasValue ? Value : 0L;
            return sum + (_children?.SumSubtrees() ?? 0);
        }
    }

    private sealed class AdaptiveByteChildren
    {
        private Node?[]? _children;
        private Node?[]? _denseChildren;
        private byte[]? _index;
        private byte[]? _keys;
        private ChildShape _shape;

        public int Count { get; private set; }

        public void Add(byte key, Node node)
        {
            switch (_shape)
            {
                case ChildShape.Empty:
                    InitializeSmall(4);
                    AddSmall(key, node);
                    return;
                case ChildShape.Node4 when Count == 4:
                    PromoteSmall(16, ChildShape.Node16);
                    AddSmall(key, node);
                    return;
                case ChildShape.Node4:
                case ChildShape.Node16 when Count < 16:
                    AddSmall(key, node);
                    return;
                case ChildShape.Node16:
                    PromoteToNode48();
                    AddNode48(key, node);
                    return;
                case ChildShape.Node48 when Count < 48:
                    AddNode48(key, node);
                    return;
                case ChildShape.Node48:
                    PromoteToNode256();
                    AddNode256(key, node);
                    return;
                case ChildShape.Node256:
                    AddNode256(key, node);
                    return;
                default:
                    throw new InvalidOperationException("Unknown adaptive child shape.");
            }
        }

        public Node GetOnlyChild()
        {
            if (Count != 1)
            {
                throw new InvalidOperationException("The node does not have exactly one child.");
            }

            return _shape switch
            {
                ChildShape.Node4 or ChildShape.Node16 => _children![0]!,
                ChildShape.Node48 => FindOnlyNode48Child(),
                ChildShape.Node256 => FindOnlyDenseChild(),
                _ => throw new InvalidOperationException("The node does not have a child.")
            };
        }

        public void Remove(byte key)
        {
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    RemoveSmall(key);
                    break;
                case ChildShape.Node48:
                    RemoveNode48(key);
                    break;
                case ChildShape.Node256:
                    RemoveNode256(key);
                    break;
                default:
                    throw new InvalidOperationException("The requested child does not exist.");
            }

            if (Count == 0)
            {
                _shape = ChildShape.Empty;
                _keys = null;
                _children = null;
                _index = null;
                _denseChildren = null;
            }
        }

        public void Replace(byte key, Node node)
        {
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    var smallIndex = _keys!.AsSpan(0, Count).IndexOf(key);
                    if (smallIndex < 0)
                    {
                        throw new InvalidOperationException("The requested child does not exist.");
                    }

                    _children![smallIndex] = node;
                    return;
                case ChildShape.Node48:
                    var encodedSlot = _index![key];
                    if (encodedSlot == 0)
                    {
                        throw new InvalidOperationException("The requested child does not exist.");
                    }

                    _children![encodedSlot - 1] = node;
                    return;
                case ChildShape.Node256:
                    if (_denseChildren![key] is null)
                    {
                        throw new InvalidOperationException("The requested child does not exist.");
                    }

                    _denseChildren[key] = node;
                    return;
                default:
                    throw new InvalidOperationException("The requested child does not exist.");
            }
        }

        public long SumSubtrees()
        {
            var sum = 0L;
            switch (_shape)
            {
                case ChildShape.Empty:
                    return 0;
                case ChildShape.Node4:
                case ChildShape.Node16:
                    for (var index = 0; index < Count; index++)
                    {
                        sum += _children![index]!.SumSubtree();
                    }

                    return sum;
                case ChildShape.Node48:
                    for (var index = 0; index < _children!.Length; index++)
                    {
                        if (_children[index] is { } child)
                        {
                            sum += child.SumSubtree();
                        }
                    }

                    return sum;
                case ChildShape.Node256:
                    for (var index = 0; index < _denseChildren!.Length; index++)
                    {
                        if (_denseChildren[index] is { } child)
                        {
                            sum += child.SumSubtree();
                        }
                    }

                    return sum;
                default:
                    throw new InvalidOperationException("Unknown adaptive child shape.");
            }
        }

        public bool TryGetValue(byte key, out Node node)
        {
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    var smallIndex = _keys!.AsSpan(0, Count).IndexOf(key);
                    if (smallIndex >= 0)
                    {
                        node = _children![smallIndex]!;
                        return true;
                    }

                    break;
                case ChildShape.Node48:
                    var encodedSlot = _index![key];
                    if (encodedSlot != 0)
                    {
                        node = _children![encodedSlot - 1]!;
                        return true;
                    }

                    break;
                case ChildShape.Node256:
                    if (_denseChildren![key] is { } denseChild)
                    {
                        node = denseChild;
                        return true;
                    }

                    break;
            }

            node = null!;
            return false;
        }

        private void AddNode256(byte key, Node node)
        {
            if (_denseChildren![key] is not null)
            {
                throw new InvalidOperationException("A child already exists for the byte.");
            }

            _denseChildren[key] = node;
            Count++;
        }

        private void AddNode48(byte key, Node node)
        {
            var indexMap = _index!;
            var children = _children!;
            if (indexMap[key] != 0)
            {
                throw new InvalidOperationException("A child already exists for the byte.");
            }

            var slot = Array.IndexOf(children, null);
            if (slot < 0)
            {
                throw new InvalidOperationException("The Node48 child storage is full.");
            }

            _keys![slot] = key;
            children[slot] = node;
            indexMap[key] = checked((byte)(slot + 1));
            Count++;
        }

        private void AddSmall(byte key, Node node)
        {
            var insertionIndex = 0;
            while (insertionIndex < Count && _keys![insertionIndex] < key)
            {
                insertionIndex++;
            }

            if (insertionIndex < Count && _keys![insertionIndex] == key)
            {
                throw new InvalidOperationException("A child already exists for the byte.");
            }

            if (insertionIndex < Count)
            {
                Array.Copy(_keys!, insertionIndex, _keys!, insertionIndex + 1, Count - insertionIndex);
                Array.Copy(_children!, insertionIndex, _children!, insertionIndex + 1, Count - insertionIndex);
            }

            _keys![insertionIndex] = key;
            _children![insertionIndex] = node;
            Count++;
        }

        private Node FindOnlyDenseChild()
        {
            foreach (var child in _denseChildren!)
            {
                if (child is not null)
                {
                    return child;
                }
            }

            throw new InvalidOperationException("The node does not have a child.");
        }

        private Node FindOnlyNode48Child()
        {
            foreach (var child in _children!)
            {
                if (child is not null)
                {
                    return child;
                }
            }

            throw new InvalidOperationException("The node does not have a child.");
        }

        private void InitializeSmall(int capacity)
        {
            _keys = new byte[capacity];
            _children = new Node?[capacity];
            _shape = capacity == 4 ? ChildShape.Node4 : ChildShape.Node16;
        }

        private void PromoteSmall(int capacity, ChildShape shape)
        {
            Array.Resize(ref _keys, capacity);
            Array.Resize(ref _children, capacity);
            _shape = shape;
        }

        private void PromoteToNode48()
        {
            var oldKeys = _keys!;
            var oldChildren = _children!;
            _keys = new byte[48];
            _children = new Node?[48];
            _index = new byte[256];
            for (var slot = 0; slot < Count; slot++)
            {
                var key = oldKeys[slot];
                _keys[slot] = key;
                _children[slot] = oldChildren[slot];
                _index[key] = checked((byte)(slot + 1));
            }

            _shape = ChildShape.Node48;
        }

        private void PromoteToNode256()
        {
            _denseChildren = new Node?[256];
            for (var slot = 0; slot < _children!.Length; slot++)
            {
                if (_children[slot] is not null)
                {
                    _denseChildren[_keys![slot]] = _children[slot];
                }
            }

            _keys = null;
            _children = null;
            _index = null;
            _shape = ChildShape.Node256;
        }

        private void RemoveNode256(byte key)
        {
            if (_denseChildren![key] is null)
            {
                throw new InvalidOperationException("The requested child does not exist.");
            }

            _denseChildren[key] = null;
            Count--;
            if (Count <= 48)
            {
                DemoteToNode48();
            }
        }

        private void RemoveNode48(byte key)
        {
            var encodedSlot = _index![key];
            if (encodedSlot == 0)
            {
                throw new InvalidOperationException("The requested child does not exist.");
            }

            var slot = encodedSlot - 1;
            _index[key] = 0;
            _keys![slot] = default;
            _children![slot] = null;
            Count--;
            if (Count <= 16)
            {
                DemoteToSmall(16, ChildShape.Node16);
            }
        }

        private void RemoveSmall(byte key)
        {
            var keys = _keys!;
            var children = _children!;
            var index = keys.AsSpan(0, Count).IndexOf(key);
            if (index < 0)
            {
                throw new InvalidOperationException("The requested child does not exist.");
            }

            Count--;
            if (index < Count)
            {
                Array.Copy(keys, index + 1, keys, index, Count - index);
                Array.Copy(children, index + 1, children, index, Count - index);
            }

            keys[Count] = default;
            children[Count] = null;
            if (_shape == ChildShape.Node16 && Count <= 4)
            {
                Array.Resize(ref _keys, 4);
                Array.Resize(ref _children, 4);
                _shape = ChildShape.Node4;
            }
        }

        private void DemoteToNode48()
        {
            var oldDense = _denseChildren!;
            _keys = new byte[48];
            _children = new Node?[48];
            _index = new byte[256];
            var slot = 0;
            for (var key = 0; key < oldDense.Length; key++)
            {
                if (oldDense[key] is not null)
                {
                    _keys[slot] = (byte)key;
                    _children[slot] = oldDense[key];
                    _index[key] = checked((byte)(slot + 1));
                    slot++;
                }
            }

            _denseChildren = null;
            _shape = ChildShape.Node48;
        }

        private void DemoteToSmall(int capacity, ChildShape shape)
        {
            var oldKeys = _keys!;
            var oldChildren = _children!;
            var oldIndex = _index!;
            _keys = new byte[capacity];
            _children = new Node?[capacity];
            var slot = 0;
            for (var key = 0; key < oldIndex.Length; key++)
            {
                var encodedSlot = oldIndex[key];
                if (encodedSlot != 0)
                {
                    _keys[slot] = (byte)key;
                    _children[slot] = oldChildren[encodedSlot - 1];
                    slot++;
                }
            }

            _index = null;
            _denseChildren = null;
            _shape = shape;
        }

        private enum ChildShape : byte
        {
            Empty,
            Node4,
            Node16,
            Node48,
            Node256
        }
    }
}
