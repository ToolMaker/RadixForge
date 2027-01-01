// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Buffers;

namespace RadixForge;

/// <summary>
/// A non-thread-safe, path-compressed adaptive radix tree over canonical bytes.
/// Thread safety and buffered visibility are supplied by <see cref="RadixIndex{TKey,TItem}" />.
/// </summary>
internal sealed class AdaptiveRadixTree<TItem>
{
    private const int BatchRemovalThreshold = 128;
    private readonly IComparer<TItem>? _itemComparer;
    private readonly IEqualityComparer<TItem> _itemEqualityComparer;
    private readonly Node _root;

    public AdaptiveRadixTree(
        IComparer<TItem>? itemComparer,
        IEqualityComparer<TItem> itemEqualityComparer)
    {
        _itemComparer = itemComparer;
        _itemEqualityComparer = itemEqualityComparer;
        _root = new Node([]);
    }

    public int Count => _root.SubtreeValueCount;

    public void Add(ReadOnlySpan<byte> key, TItem item)
    {
        if (_root.SubtreeValueCount == int.MaxValue)
        {
            throw new InvalidOperationException("The radix index cannot contain more than Int32.MaxValue values.");
        }

        var node = _root;
        var offset = 0;
        while (offset < key.Length)
        {
            var firstByte = key[offset];
            if (!node.TryGetChild(firstByte, out var child))
            {
                var leaf = new Node(key[offset..].ToArray());
                leaf.AddValue(item, _itemComparer, _itemEqualityComparer);
                leaf.SubtreeValueCount = 1;
                node.AddChild(firstByte, leaf);
                IncrementAncestors(node);
                return;
            }

            var remaining = key[offset..];
            var segment = child.Segment.AsSpan();
            var commonLength = remaining.CommonPrefixLength(segment);
            if (commonLength == segment.Length)
            {
                offset += commonLength;
                node = child;
                continue;
            }

            var branch = new Node(segment[..commonLength].ToArray())
            {
                SubtreeValueCount = child.SubtreeValueCount
            };
            child.Segment = segment[commonLength..].ToArray();
            node.ReplaceChild(firstByte, branch);
            branch.AddChild(child.Segment[0], child);

            var nextOffset = offset + commonLength;
            if (nextOffset == key.Length)
            {
                branch.AddValue(item, _itemComparer, _itemEqualityComparer);
            }
            else
            {
                var leaf = new Node(key[nextOffset..].ToArray());
                leaf.AddValue(item, _itemComparer, _itemEqualityComparer);
                leaf.SubtreeValueCount = 1;
                branch.AddChild(leaf.Segment[0], leaf);
            }

            branch.SubtreeValueCount++;
            IncrementAncestors(node);
            return;
        }

        node.AddValue(item, _itemComparer, _itemEqualityComparer);
        IncrementAncestors(node);
    }

    public Selection Select(ReadOnlySpan<byte> key, bool includeDescendants) =>
        new(this, key, includeDescendants);

    internal interface ISelection
    {
        int Count { get; }
        void CopyTo(ValueSink sink);
    }

    // A selection is only used while the caller holds the read lock. Keep
    // the located node for both sizing the snapshot and copying its values.
    internal readonly ref struct Selection : ISelection
    {
        private readonly Node? _node;
        private readonly bool _includeDescendants;

        public Selection(AdaptiveRadixTree<TItem> tree, ReadOnlySpan<byte> key, bool includeDescendants)
        {
            _node = includeDescendants ? tree.FindPrefixNode(key) : tree.FindExactNode(key);
            _includeDescendants = includeDescendants;
        }

        public int Count => _node is null ? 0 : _includeDescendants ? _node.SubtreeValueCount : _node.ValueCount;

        public void CopyTo(ValueSink sink)
        {
            if (_node is null)
            {
                return;
            }

            if (_includeDescendants && _node.ChildCount != 0)
            {
                VisitSubtree(_node, sink);
            }
            else
            {
                _node.VisitValues(sink);
            }
        }
    }

    // Snapshots and visitors share traversal. A list sink can copy an entire
    // terminal without allocating a delegate or calling it for every value.
    internal readonly struct ValueSink
    {
        private readonly ICollection<TItem>? _results;
        private readonly Action<TItem>? _visitor;

        public ValueSink(ICollection<TItem> results) => _results = results;
        public ValueSink(Action<TItem> visitor) => _visitor = visitor;

        public void Add(TItem value)
        {
            if (_results is not null)
            {
                _results.Add(value);
            }
            else
            {
                _visitor!(value);
            }
        }

        public void AddRange(List<TItem> values)
        {
            // Only an ordinary List can bypass ICollection.Add. A derived
            // collection may implement its own insertion semantics.
            if (_results?.GetType() == typeof(List<TItem>))
            {
                ((List<TItem>)_results).AddRange(values);
                return;
            }

            foreach (var value in values)
            {
                Add(value);
            }
        }
    }

    public void Clear() => _root.Clear();

    public int CountByPrefix(ReadOnlySpan<byte> prefix)
        => FindPrefixNode(prefix)?.SubtreeValueCount ?? 0;

    public int CountExact(ReadOnlySpan<byte> key)
        => FindExactNode(key)?.ValueCount ?? 0;

    public int CountInRange(
        ReadOnlySpan<byte> lowerBound,
        bool hasLowerBound,
        bool includeLowerBound,
        ReadOnlySpan<byte> upperBound,
        bool hasUpperBound,
        bool includeUpperBound)
    {
        var start = _root;
        if (hasLowerBound && hasUpperBound)
        {
            if (lowerBound.SequenceEqual(upperBound))
            {
                return includeLowerBound && includeUpperBound ? CountExact(lowerBound) : 0;
            }

            // Siblings before a shared path cancel when subtracting the two ranks.
            // A bound that stops or differs inside a compressed segment still needs
            // the existing rank logic at the parent.
            while (!lowerBound.IsEmpty && !upperBound.IsEmpty && lowerBound[0] == upperBound[0])
            {
                if (!start.TryGetChild(lowerBound[0], out var child))
                {
                    return 0;
                }

                var segment = child.Segment.AsSpan();
                if (!lowerBound.StartsWith(segment) || !upperBound.StartsWith(segment))
                {
                    break;
                }

                start = child;
                lowerBound = lowerBound[segment.Length..];
                upperBound = upperBound[segment.Length..];
            }
        }

        var valuesBeforeLower = hasLowerBound
            ? CountBefore(start, lowerBound, includeEqual: !includeLowerBound)
            : 0;
        var valuesThroughUpper = hasUpperBound
            ? CountBefore(start, upperBound, includeEqual: includeUpperBound)
            : start.SubtreeValueCount;
        var count = valuesThroughUpper - valuesBeforeLower;
        return count > 0 ? count : 0;
    }

    public int CountMatchingValue(ReadOnlySpan<byte> key, TItem item)
        => FindExactNode(key)?.CountMatchingValue(item, _itemEqualityComparer) ?? 0;

    public IEnumerable<TItem> EnumerateMatching(byte[] key, bool includeDescendants)
    {
        var node = includeDescendants ? FindPrefixNode(key) : FindExactNode(key);
        if (node is null)
        {
            yield break;
        }

        if (!includeDescendants)
        {
            if (node.HasSingleValue)
            {
                yield return node.SingleValue;
            }
            else if (node.ListValues is not null)
            {
                foreach (var value in node.ListValues)
                {
                    yield return value;
                }
            }

            yield break;
        }

        var stack = new Stack<Node>();
        stack.Push(node);
        while (stack.TryPop(out var current))
        {
            if (current.HasSingleValue)
            {
                yield return current.SingleValue;
            }
            else if (current.ListValues is not null)
            {
                foreach (var value in current.ListValues)
                {
                    yield return value;
                }
            }

            current.PushChildrenDescending(stack);
        }
    }

    public bool Remove(ReadOnlySpan<byte> key, TItem item)
    {
        var node = FindExactNode(key);
        if (node is null || !node.RemoveValue(item, _itemEqualityComparer))
        {
            return false;
        }

        FinishRemoval(node, 1);
        return true;
    }

    private void FinishRemoval(Node node, int count)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            current.SubtreeValueCount -= count;
        }

        if (node.ValueCount != 0)
        {
            return;
        }

        while (!ReferenceEquals(node, _root))
        {
            var parent = node.Parent!;
            var childKey = node.Segment[0];
            if (node.SubtreeValueCount == 0)
            {
                parent.RemoveChild(childKey);
            }
            else if (node.ValueCount == 0 && node.ChildCount == 1)
            {
                var child = node.GetOnlyChild();
                child.Segment = Concat(node.Segment, child.Segment);
                parent.ReplaceChild(childKey, child);
            }

            node = parent;
        }
    }

    // Replay under the owner's exclusive lock. The source is unchanged until
    // the caller clears it and the target copies any bytes it needs to retain.
    public int ApplyTo(AdaptiveRadixTree<TItem> target, bool remove)
    {
        if (Count == 0)
        {
            return 0;
        }

        var applied = 0;
        var stack = new PooledRangeFrameStack();
        Span<byte> path = stackalloc byte[256];
        byte[]? rented = null;
        try
        {
            stack.Push(_root, 0, BoundRelation.Equal, BoundRelation.Equal);
            while (stack.TryPop(out var frame))
            {
                var node = frame.Node;
                var length = checked(frame.Depth + node.Segment.Length);
                if (length > path.Length)
                {
                    var expanded = ArrayPool<byte>.Shared.Rent(length);
                    path[..frame.Depth].CopyTo(expanded);
                    if (rented is not null)
                    {
                        ArrayPool<byte>.Shared.Return(rented, clearArray: true);
                    }

                    path = rented = expanded;
                }

                // Depth-first traversal leaves the parent prefix in place
                // even when returning from a longer sibling.
                node.Segment.CopyTo(path[frame.Depth..]);
                var key = path[..length];
                if (node.HasSingleValue)
                {
                    applied += target.ApplyEntry(key, node.SingleValue, remove);
                }
                else if (node.ListValues is { } values)
                {
                    applied += target.ApplyValues(key, values, remove);
                }

                node.PushChildrenDescending(
                    ref stack, length, BoundRelation.Equal, BoundRelation.Equal, byte.MinValue, byte.MaxValue);
            }

            return applied;
        }
        finally
        {
            stack.Dispose();
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented, clearArray: true);
            }
        }
    }

    private int ApplyEntry(ReadOnlySpan<byte> key, TItem item, bool remove)
    {
        if (remove)
        {
            return Remove(key, item) ? 1 : 0;
        }

        Add(key, item);
        return 1;
    }

    private int ApplyValues(ReadOnlySpan<byte> key, List<TItem> values, bool remove)
    {
        if (remove && values.Count >= BatchRemovalThreshold
            && FindExactNode(key) is { ListValues: not null } terminal)
        {
            var removed = terminal.RemoveValues(values, _itemEqualityComparer);
            if (removed > 0)
            {
                FinishRemoval(terminal, removed);
            }

            return removed;
        }

        var applied = 0;
        foreach (var item in values)
        {
            applied += ApplyEntry(key, item, remove);
        }

        return applied;
    }

    public int VisitMatching(ReadOnlySpan<byte> key, bool includeDescendants, ValueSink sink)
    {
        var selection = Select(key, includeDescendants);
        selection.CopyTo(sink);
        return selection.Count;
    }

    public int VisitInRange(
        ReadOnlySpan<byte> lowerBound,
        bool hasLowerBound,
        bool includeLowerBound,
        ReadOnlySpan<byte> upperBound,
        bool hasUpperBound,
        bool includeUpperBound,
        ValueSink sink)
    {
        if (_root.SubtreeValueCount == 0)
        {
            return 0;
        }

        var start = _root;
        var parentDepth = 0;
        if (hasLowerBound && hasUpperBound)
        {
            var common = lowerBound.CommonPrefixLength(upperBound);
            if (common == lowerBound.Length && common == upperBound.Length)
            {
                return includeLowerBound && includeUpperBound
                    ? VisitMatching(lowerBound, includeDescendants: false, sink)
                    : 0;
            }

            // All keys in the interval share the common prefix. Skip complete
            // ancestors only. The first partial segment still needs both bounds.
            var offset = 0;
            while (offset < common)
            {
                if (!start.TryGetChild(lowerBound[offset], out var child))
                {
                    return 0;
                }

                var segment = child.Segment.AsSpan();
                if (segment.Length > common - offset)
                {
                    break;
                }
                if (!segment.SequenceEqual(lowerBound.Slice(offset, segment.Length)))
                {
                    return 0;
                }

                parentDepth = offset;
                offset += segment.Length;
                start = child;
            }
        }

        if (!hasLowerBound && !hasUpperBound)
        {
            VisitSubtree(_root, sink);
            return _root.SubtreeValueCount;
        }

        var visited = 0;
        var stack = new PooledRangeFrameStack();
        try
        {
            stack.Push(
                start,
                parentDepth,
                BoundRelation.Equal,
                BoundRelation.Equal);
            while (stack.TryPop(out var frame))
            {
                var node = frame.Node;
                var lowerRelation = hasLowerBound
                    ? AdvanceRelation(
                        frame.LowerRelation,
                        frame.Depth,
                        node.Segment,
                        lowerBound)
                    : BoundRelation.Greater;
                var upperRelation = hasUpperBound
                    ? AdvanceRelation(
                        frame.UpperRelation,
                        frame.Depth,
                        node.Segment,
                        upperBound)
                    : BoundRelation.Less;
                var depth = frame.Depth + node.Segment.Length;

                if ((hasLowerBound && lowerRelation == BoundRelation.Less)
                    || (hasUpperBound && upperRelation == BoundRelation.Greater))
                {
                    continue;
                }

                var terminalIncluded = IsTerminalInRange(
                    node,
                    depth,
                    lowerRelation,
                    lowerBound,
                    hasLowerBound,
                    includeLowerBound,
                    upperRelation,
                    upperBound,
                    hasUpperBound,
                    includeUpperBound);
                if (node.ChildCount == 0)
                {
                    if (terminalIncluded)
                    {
                        node.VisitValues(sink);
                        visited += node.ValueCount;
                    }

                    continue;
                }

                var lowerDescendantsIncluded = !hasLowerBound
                    || lowerRelation == BoundRelation.Greater
                    || (lowerRelation == BoundRelation.Equal && depth >= lowerBound.Length);
                var upperDescendantsIncluded = !hasUpperBound
                    || upperRelation == BoundRelation.Less;

                if (lowerDescendantsIncluded
                    && upperDescendantsIncluded
                    && (node.ValueCount == 0 || terminalIncluded))
                {
                    VisitSubtree(node, sink);
                    visited += node.SubtreeValueCount;
                    continue;
                }

                if (terminalIncluded)
                {
                    node.VisitValues(sink);
                    visited += node.ValueCount;
                }

                if (hasUpperBound
                    && upperRelation == BoundRelation.Equal
                    && depth >= upperBound.Length)
                {
                    continue;
                }

                var minimumChildKey = hasLowerBound
                    && lowerRelation == BoundRelation.Equal
                    && depth < lowerBound.Length
                        ? lowerBound[depth]
                        : byte.MinValue;
                var maximumChildKey = hasUpperBound
                    && upperRelation == BoundRelation.Equal
                    && depth < upperBound.Length
                        ? upperBound[depth]
                        : byte.MaxValue;

                node.PushChildrenDescending(
                    ref stack,
                    depth,
                    lowerRelation,
                    upperRelation,
                    minimumChildKey,
                    maximumChildKey);
            }
        }
        finally
        {
            stack.Dispose();
        }

        return visited;
    }

    private static BoundRelation AdvanceRelation(
        BoundRelation relation,
        int depth,
        ReadOnlySpan<byte> segment,
        ReadOnlySpan<byte> bound)
    {
        if (relation != BoundRelation.Equal)
        {
            return relation;
        }

        for (var index = 0; index < segment.Length; index++)
        {
            var boundIndex = depth + index;
            if (boundIndex >= bound.Length)
            {
                return BoundRelation.Greater;
            }

            var segmentByte = segment[index];
            var boundByte = bound[boundIndex];
            if (segmentByte < boundByte)
            {
                return BoundRelation.Less;
            }

            if (segmentByte > boundByte)
            {
                return BoundRelation.Greater;
            }
        }

        return BoundRelation.Equal;
    }

    private static int CountBefore(Node node, ReadOnlySpan<byte> bound, bool includeEqual)
    {
        var count = 0;
        var offset = 0;
        while (true)
        {
            if (offset == bound.Length)
            {
                return includeEqual ? count + node.ValueCount : count;
            }

            count += node.ValueCount;
            var targetByte = bound[offset];
            count += node.CountChildValuesBefore(targetByte);
            if (!node.TryGetChild(targetByte, out var child))
            {
                return count;
            }

            var remaining = bound[offset..];
            var segment = child.Segment.AsSpan();
            var commonLength = remaining.CommonPrefixLength(segment);
            if (commonLength != segment.Length)
            {
                if (commonLength < remaining.Length
                    && segment[commonLength] < remaining[commonLength])
                {
                    count += child.SubtreeValueCount;
                }

                return count;
            }

            offset += commonLength;
            node = child;
        }
    }

    private static bool IsTerminalInRange(
        Node node,
        int depth,
        BoundRelation lowerRelation,
        ReadOnlySpan<byte> lowerBound,
        bool hasLowerBound,
        bool includeLowerBound,
        BoundRelation upperRelation,
        ReadOnlySpan<byte> upperBound,
        bool hasUpperBound,
        bool includeUpperBound)
    {
        if (node.ValueCount == 0)
        {
            return false;
        }

        if (hasLowerBound)
        {
            var terminalRelation = GetTerminalRelation(lowerRelation, depth, lowerBound.Length);
            if (terminalRelation == BoundRelation.Less
                || (terminalRelation == BoundRelation.Equal && !includeLowerBound))
            {
                return false;
            }
        }

        if (hasUpperBound)
        {
            var terminalRelation = GetTerminalRelation(upperRelation, depth, upperBound.Length);
            if (terminalRelation == BoundRelation.Greater
                || (terminalRelation == BoundRelation.Equal && !includeUpperBound))
            {
                return false;
            }
        }

        return true;
    }

    private static BoundRelation GetTerminalRelation(
        BoundRelation prefixRelation,
        int keyLength,
        int boundLength)
    {
        if (prefixRelation != BoundRelation.Equal)
        {
            return prefixRelation;
        }

        return keyLength < boundLength
            ? BoundRelation.Less
            : keyLength == boundLength
                ? BoundRelation.Equal
                : BoundRelation.Greater;
    }

    private static byte[] Concat(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        var result = GC.AllocateUninitializedArray<byte>(checked(first.Length + second.Length));
        first.CopyTo(result);
        second.CopyTo(result.AsSpan(first.Length));
        return result;
    }

    private Node? FindExactNode(ReadOnlySpan<byte> key)
    {
        var node = _root;
        var offset = 0;
        while (offset < key.Length)
        {
            if (!node.TryGetChild(key[offset], out var child))
            {
                return null;
            }

            var segment = child.Segment.AsSpan();
            if (!key[offset..].StartsWith(segment))
            {
                return null;
            }

            offset += segment.Length;
            node = child;
        }

        return node;
    }

    private Node? FindPrefixNode(ReadOnlySpan<byte> prefix)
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

    private static void IncrementAncestors(Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            current.SubtreeValueCount++;
        }
    }

    private static void VisitSubtree(Node node, ValueSink sink)
    {
        var stack = new PooledNodeStack();
        try
        {
            stack.Push(node);
            while (stack.TryPop(out var current))
            {
                current.VisitValues(sink);
                current.PushChildrenDescending(ref stack);
            }
        }
        finally
        {
            stack.Dispose();
        }
    }

    private ref struct PooledNodeStack
    {
        private Node[]? _items;
        private int _count;

        public PooledNodeStack()
        {
            _items = ArrayPool<Node>.Shared.Rent(16);
        }

        public void Dispose()
        {
            if (_items is not null)
            {
                ArrayPool<Node>.Shared.Return(_items, clearArray: true);
                _items = null;
                _count = 0;
            }
        }

        public void Push(Node node)
        {
            var items = _items!;
            if (_count == items.Length)
            {
                var expanded = ArrayPool<Node>.Shared.Rent(checked(items.Length * 2));
                items.AsSpan(0, _count).CopyTo(expanded);
                ArrayPool<Node>.Shared.Return(items, clearArray: true);
                _items = items = expanded;
            }

            items[_count++] = node;
        }

        public bool TryPop(out Node node)
        {
            if (_count == 0)
            {
                node = null!;
                return false;
            }

            var index = --_count;
            node = _items![index];
            _items[index] = null!;
            return true;
        }
    }

    private ref struct PooledRangeFrameStack
    {
        private RangeFrame[]? _items;
        private int _count;

        public PooledRangeFrameStack()
        {
            _items = ArrayPool<RangeFrame>.Shared.Rent(16);
        }

        public void Dispose()
        {
            if (_items is not null)
            {
                _items.AsSpan(0, _count).Clear();
                ArrayPool<RangeFrame>.Shared.Return(_items, clearArray: false);
                _items = null;
                _count = 0;
            }
        }

        public void Push(
            Node node,
            int depth,
            BoundRelation lowerRelation,
            BoundRelation upperRelation)
        {
            var items = _items!;
            if (_count == items.Length)
            {
                var expanded = ArrayPool<RangeFrame>.Shared.Rent(checked(items.Length * 2));
                items.AsSpan(0, _count).CopyTo(expanded);
                items.AsSpan(0, _count).Clear();
                ArrayPool<RangeFrame>.Shared.Return(items, clearArray: false);
                _items = items = expanded;
            }

            items[_count++] = new RangeFrame(
                node,
                depth,
                lowerRelation,
                upperRelation);
        }

        public bool TryPop(out RangeFrame frame)
        {
            if (_count == 0)
            {
                frame = default;
                return false;
            }

            var index = --_count;
            frame = _items![index];
            _items[index] = default;
            return true;
        }
    }

    private readonly struct RangeFrame(
        Node node,
        int depth,
        BoundRelation lowerRelation,
        BoundRelation upperRelation)
    {
        public Node Node { get; } = node;

        public int Depth { get; } = depth;

        public BoundRelation LowerRelation { get; } = lowerRelation;

        public BoundRelation UpperRelation { get; } = upperRelation;
    }

    private enum BoundRelation : sbyte
    {
        Less = -1,
        Equal,
        Greater
    }

    private sealed class Node(byte[] segment)
    {
        private const int ValueCountCacheThreshold = 16;
        private AdaptiveByteChildren? _children;
        private bool _hasSingleValue;
        private TItem? _singleValue;
        private List<TItem>? _values;
        private RadixValueMultiset<TItem>? _valueCounts;

        public int ChildCount => _children?.Count ?? 0;

        public Node? Parent { get; private set; }

        public byte[] Segment { get; set; } = segment;

        public int SubtreeValueCount { get; set; }

        public bool HasSingleValue => _hasSingleValue;

        public List<TItem>? ListValues => _values;

        public TItem SingleValue => _singleValue!;

        public int ValueCount => _values?.Count ?? (_hasSingleValue ? 1 : 0);

        public int CountChildValuesBefore(byte key)
            => _children?.CountValuesBefore(key, SubtreeValueCount - ValueCount) ?? 0;

        public void AddChild(byte key, Node child)
        {
            child.Parent = this;
            (_children ??= new AdaptiveByteChildren()).Add(key, child);
        }

        public void AddValue(
            TItem value,
            IComparer<TItem>? comparer,
            IEqualityComparer<TItem> equalityComparer)
        {
            if (!_hasSingleValue && _values is null)
            {
                _singleValue = value;
                _hasSingleValue = true;
                return;
            }

            if (_hasSingleValue)
            {
                var promotedValues = new List<TItem>(2) { _singleValue! };
                if (comparer is null)
                {
                    promotedValues.Add(value);
                }
                else
                {
                    var promotedIndex = promotedValues.BinarySearch(value, comparer);
                    promotedValues.Insert(promotedIndex < 0 ? ~promotedIndex : promotedIndex, value);
                }

                _values = promotedValues;
                _singleValue = default;
                _hasSingleValue = false;
                return;
            }

            var values = _values!;
            int index;
            if (comparer is null)
            {
                index = values.Count;
                values.Add(value);
            }
            else
            {
                index = values.BinarySearch(value, comparer);
                if (index < 0)
                {
                    index = ~index;
                }

                values.Insert(index, value);
            }

            try
            {
                if (_valueCounts is not null)
                {
                    _valueCounts.Add(value);
                }
                else if (values.Count >= ValueCountCacheThreshold)
                {
                    RebuildValueCounts(equalityComparer);
                }
            }
            catch
            {
                values.RemoveAt(index);
                throw;
            }
        }

        public void Clear()
        {
            _children = null;
            _hasSingleValue = false;
            _singleValue = default;
            _values = null;
            _valueCounts = null;
            SubtreeValueCount = 0;
        }

        public int CountMatchingValue(TItem value, IEqualityComparer<TItem> equalityComparer)
        {
            if (_hasSingleValue)
            {
                return equalityComparer.Equals(_singleValue!, value) ? 1 : 0;
            }

            if (_valueCounts is not null)
            {
                return _valueCounts.GetCount(value);
            }

            var count = 0;
            if (_values is null)
            {
                return count;
            }

            foreach (var existing in _values)
            {
                if (equalityComparer.Equals(existing, value))
                {
                    count++;
                }
            }

            return count;
        }

        public Node GetOnlyChild() => _children!.GetOnlyChild();

        public void PushChildrenDescending(Stack<Node> stack)
            => _children?.PushDescending(stack);

        public void PushChildrenDescending(ref PooledNodeStack stack)
        {
            if (_children is not null)
            {
                _children.PushDescending(ref stack);
            }
        }

        public void PushChildrenDescending(
            ref PooledRangeFrameStack stack,
            int depth,
            BoundRelation lowerRelation,
            BoundRelation upperRelation,
            byte minimumChildKey,
            byte maximumChildKey)
        {
            if (_children is not null)
            {
                _children.PushDescending(
                    ref stack,
                    depth,
                    lowerRelation,
                    upperRelation,
                    minimumChildKey,
                    maximumChildKey);
            }
        }

        public void RemoveChild(byte key)
        {
            var child = _children!.Remove(key);
            child.Parent = null;
            if (_children.Count == 0)
            {
                _children = null;
            }
        }

        public bool RemoveValue(TItem value, IEqualityComparer<TItem> equalityComparer)
        {
            if (_hasSingleValue)
            {
                if (!equalityComparer.Equals(_singleValue!, value))
                {
                    return false;
                }

                _singleValue = default;
                _hasSingleValue = false;
                return true;
            }

            if (_values is null)
            {
                return false;
            }

            var index = FindRemovalIndex(_values, value, equalityComparer);
            if (index < 0 || (_valueCounts is not null && !_valueCounts.TryTake(value)))
            {
                return false;
            }

            _values.RemoveAt(index);
            DemoteValues();
            return true;
        }

        private int FindRemovalIndex(List<TItem> values, TItem value, IEqualityComparer<TItem> equalityComparer)
        {
            var useListEquality = values.Count >= 2 * ValueCountCacheThreshold
                && (ReferenceEquals(equalityComparer, EqualityComparer<TItem>.Default)
                    || ReferenceEquals(equalityComparer, StringComparer.Ordinal));
            if (useListEquality && equalityComparer.Equals(values[0], value))
            {
                return 0;
            }

            var occurrences = _valueCounts?.GetCount(value);
            if (occurrences == 0)
            {
                return -1;
            }

            if (useListEquality)
            {
                // Removing a duplicate must still take the first equivalent instance.
                return occurrences == 1 && equalityComparer.Equals(values[^1], value)
                    ? values.Count - 1
                    : values.IndexOf(value);
            }

            for (var i = 0; i < values.Count; i++)
            {
                if (equalityComparer.Equals(values[i], value))
                {
                    return i;
                }
            }

            return -1;
        }

        // Plan the removals before moving any values. A throwing user comparer
        // must never leave a half-filtered list, or consume the replay source.
        public int RemoveValues(List<TItem> removals, IEqualityComparer<TItem> equalityComparer)
        {
            var values = _values!;
            var slots = ArrayPool<int>.Shared.Rent(Math.Min(values.Count, removals.Count));
            try
            {
                var count = SelectRemovals(values, removals, equalityComparer, slots);
                if (count == 0)
                {
                    return 0;
                }

                var selected = slots.AsSpan(0, count);
                UpdateValueCounts(values, selected);
                if (selected[^1] - selected[0] + 1 == count)
                {
                    values.RemoveRange(selected[0], count);
                }
                else
                {
                    // Each remaining value moves at most once, in its original order.
                    var write = selected[0];
                    var next = 1;
                    for (var read = write + 1; read < values.Count; read++)
                    {
                        if (next < count && read == selected[next])
                        {
                            next++;
                        }
                        else
                        {
                            values[write++] = values[read];
                        }
                    }

                    values.RemoveRange(write, count);
                }

                DemoteValues();
                return count;
            }
            finally
            {
                ArrayPool<int>.Shared.Return(slots);
            }
        }

        private int SelectRemovals(
            List<TItem> values, List<TItem> removals, IEqualityComparer<TItem> equalityComparer, Span<int> slots)
        {
            // A drain in insertion order needs neither a frequency table nor
            // a scan of a potentially very large untouched suffix.
            var prefix = 0;
            while (prefix < removals.Count && prefix < values.Count
                && equalityComparer.Equals(values[prefix], removals[prefix]))
            {
                slots[prefix] = prefix;
                prefix++;
            }

            if (prefix == removals.Count || prefix == values.Count)
            {
                return prefix;
            }

            // A reverse drain must not select a later duplicate. Only take
            // this shortcut if the existing cache proves each item unique.
            if (prefix == 0 && removals.Count <= values.Count && _valueCounts is not null)
            {
                var tail = 0;
                while (tail < removals.Count
                    && equalityComparer.Equals(values[values.Count - 1 - tail], removals[tail])
                    && _valueCounts.GetCount(removals[tail]) == 1)
                {
                    slots[removals.Count - 1 - tail] = values.Count - 1 - tail;
                    tail++;
                }

                if (tail == removals.Count)
                {
                    return tail;
                }
            }

            var pending = new RadixValueMultiset<TItem>(equalityComparer, removals.Count - prefix);
            for (var i = prefix; i < removals.Count; i++)
            {
                pending.Add(removals[i]);
            }

            // Each tombstone consumes the first still-unclaimed equal instance.
            var count = prefix;
            for (var i = prefix; i < values.Count && count < removals.Count; i++)
            {
                if (pending.TryTake(values[i]))
                {
                    slots[count++] = i;
                }
            }

            return count;
        }

        private void UpdateValueCounts(List<TItem> values, ReadOnlySpan<int> selected)
        {
            if (_valueCounts is null || values.Count - selected.Length < ValueCountCacheThreshold / 2)
            {
                return;
            }

            try
            {
                foreach (var slot in selected)
                {
                    if (!_valueCounts.TryTake(values[slot]))
                    {
                        throw new InvalidOperationException("The terminal's value counts do not match its contents.");
                    }
                }
            }
            catch
            {
                // The list is still intact. Fall back to counting it directly.
                _valueCounts = null;
                throw;
            }
        }

        private void DemoteValues()
        {
            if (_values!.Count < ValueCountCacheThreshold / 2)
            {
                _valueCounts = null;
            }

            if (_values.Count <= 1)
            {
                _hasSingleValue = _values.Count == 1;
                _singleValue = _hasSingleValue ? _values[0] : default;
                _values = null;
            }
        }

        public void VisitValues(ValueSink sink)
        {
            if (_hasSingleValue)
            {
                sink.Add(_singleValue!);
            }
            else if (_values is not null)
            {
                sink.AddRange(_values);
            }
        }

        public void ReplaceChild(byte key, Node child)
        {
            var previous = _children!.Replace(key, child);
            previous.Parent = null;
            child.Parent = this;
        }

        public bool TryGetChild(byte key, out Node child)
        {
            if (_children is not null)
            {
                return _children.TryGetValue(key, out child);
            }

            child = null!;
            return false;
        }

        private void RebuildValueCounts(IEqualityComparer<TItem> equalityComparer)
        {
            if (_values is null || _values.Count < ValueCountCacheThreshold)
            {
                _valueCounts = null;
                return;
            }

            var counts = new RadixValueMultiset<TItem>(
                equalityComparer,
                _values.Count);
            foreach (var value in _values)
            {
                counts.Add(value);
            }

            _valueCounts = counts;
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

        public int CountValuesBefore(byte exclusiveKey, int total)
        {
            var count = 0;
            // For a wide node, sum the shorter side of the partition.
            var fromEnd = exclusiveKey > 128;
            var first = fromEnd ? (int)exclusiveKey : 0;
            var end = fromEnd ? 256 : (int)exclusiveKey;
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    for (var index = 0; index < Count; index++)
                    {
                        if (_keys![index] >= exclusiveKey)
                        {
                            break;
                        }

                        count += _children![index]!.SubtreeValueCount;
                    }

                    return count;
                case ChildShape.Node48:
                    for (var key = first; key < end; key++)
                    {
                        var encodedSlot = _index![key];
                        if (encodedSlot != 0)
                        {
                            count += _children![encodedSlot - 1]!.SubtreeValueCount;
                        }
                    }

                    break;
                case ChildShape.Node256:
                    for (var key = first; key < end; key++)
                    {
                        if (_denseChildren![key] is { } child)
                        {
                            count += child.SubtreeValueCount;
                        }
                    }

                    break;
            }

            return fromEnd ? total - count : count;
        }

        public void PushDescending(Stack<Node> stack)
        {
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    for (var index = Count - 1; index >= 0; index--)
                    {
                        stack.Push(_children![index]!);
                    }

                    break;
                case ChildShape.Node48:
                    for (var key = (int)byte.MaxValue; key >= 0; key--)
                    {
                        var encodedSlot = _index![key];
                        if (encodedSlot != 0)
                        {
                            stack.Push(_children![encodedSlot - 1]!);
                        }
                    }

                    break;
                case ChildShape.Node256:
                    for (var key = (int)byte.MaxValue; key >= 0; key--)
                    {
                        if (_denseChildren![key] is { } child)
                        {
                            stack.Push(child);
                        }
                    }

                    break;
            }
        }

        public void PushDescending(ref PooledNodeStack stack)
        {
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    for (var index = Count - 1; index >= 0; index--)
                    {
                        stack.Push(_children![index]!);
                    }

                    break;
                case ChildShape.Node48:
                    for (var key = (int)byte.MaxValue; key >= 0; key--)
                    {
                        var encodedSlot = _index![key];
                        if (encodedSlot != 0)
                        {
                            stack.Push(_children![encodedSlot - 1]!);
                        }
                    }

                    break;
                case ChildShape.Node256:
                    for (var key = (int)byte.MaxValue; key >= 0; key--)
                    {
                        if (_denseChildren![key] is { } child)
                        {
                            stack.Push(child);
                        }
                    }

                    break;
            }
        }

        public void PushDescending(
            ref PooledRangeFrameStack stack,
            int depth,
            BoundRelation lowerRelation,
            BoundRelation upperRelation,
            byte minimumChildKey,
            byte maximumChildKey)
        {
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    for (var index = Count - 1; index >= 0; index--)
                    {
                        var key = _keys![index];
                        if (key > maximumChildKey)
                        {
                            continue;
                        }

                        if (key < minimumChildKey)
                        {
                            break;
                        }

                        stack.Push(
                            _children![index]!,
                            depth,
                            lowerRelation,
                            upperRelation);
                    }

                    break;
                case ChildShape.Node48:
                    for (var key = (int)maximumChildKey; key >= minimumChildKey; key--)
                    {
                        var encodedSlot = _index![key];
                        if (encodedSlot != 0)
                        {
                            stack.Push(
                                _children![encodedSlot - 1]!,
                                depth,
                                lowerRelation,
                                upperRelation);
                        }
                    }

                    break;
                case ChildShape.Node256:
                    for (var key = (int)maximumChildKey; key >= minimumChildKey; key--)
                    {
                        if (_denseChildren![key] is { } child)
                        {
                            stack.Push(
                                child,
                                depth,
                                lowerRelation,
                                upperRelation);
                        }
                    }

                    break;
            }
        }

        public Node Remove(byte key)
        {
            return _shape switch
            {
                ChildShape.Node4 or ChildShape.Node16 => RemoveSmall(key),
                ChildShape.Node48 => RemoveNode48(key),
                ChildShape.Node256 => RemoveNode256(key),
                _ => throw new InvalidOperationException("The requested child does not exist.")
            };
        }

        public Node Replace(byte key, Node node)
        {
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    {
                        var slot = _keys!.AsSpan(0, Count).IndexOf(key);
                        if (slot < 0)
                        {
                            throw new InvalidOperationException("The requested child does not exist.");
                        }

                        var previous = _children![slot]!;
                        _children[slot] = node;
                        return previous;
                    }
                case ChildShape.Node48:
                    {
                        var encodedSlot = _index![key];
                        if (encodedSlot == 0)
                        {
                            throw new InvalidOperationException("The requested child does not exist.");
                        }

                        var previous = _children![encodedSlot - 1]!;
                        _children[encodedSlot - 1] = node;
                        return previous;
                    }
                case ChildShape.Node256:
                    {
                        var previous = _denseChildren![key]
                            ?? throw new InvalidOperationException("The requested child does not exist.");
                        _denseChildren[key] = node;
                        return previous;
                    }
                default:
                    throw new InvalidOperationException("The requested child does not exist.");
            }
        }

        public bool TryGetValue(byte key, out Node node)
        {
            switch (_shape)
            {
                case ChildShape.Node4:
                case ChildShape.Node16:
                    {
                        var slot = _keys!.AsSpan(0, Count).IndexOf(key);
                        if (slot >= 0)
                        {
                            node = _children![slot]!;
                            return true;
                        }

                        break;
                    }
                case ChildShape.Node48:
                    {
                        var encodedSlot = _index![key];
                        if (encodedSlot != 0)
                        {
                            node = _children![encodedSlot - 1]!;
                            return true;
                        }

                        break;
                    }
                case ChildShape.Node256 when _denseChildren![key] is { } child:
                    node = child;
                    return true;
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
            if (_index![key] != 0)
            {
                throw new InvalidOperationException("A child already exists for the byte.");
            }

            var slot = Array.IndexOf(_children!, null);
            if (slot < 0)
            {
                throw new InvalidOperationException("The Node48 child storage is full.");
            }

            _children![slot] = node;
            _index[key] = checked((byte)(slot + 1));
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

        private void DemoteToNode48()
        {
            var oldDense = _denseChildren!;
            _keys = null;
            _children = new Node?[48];
            _index = new byte[256];
            var slot = 0;
            for (var key = 0; key < oldDense.Length; key++)
            {
                if (oldDense[key] is not null)
                {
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
            _keys = null;
            _children = new Node?[48];
            _index = new byte[256];
            for (var slot = 0; slot < Count; slot++)
            {
                var key = oldKeys[slot];
                _children[slot] = oldChildren[slot];
                _index[key] = checked((byte)(slot + 1));
            }

            _shape = ChildShape.Node48;
        }

        private void PromoteToNode256()
        {
            _denseChildren = new Node?[256];
            // Node48 already maps every edge byte to its encoded slot.
            for (var key = 0; key < _index!.Length; key++)
            {
                var slot = _index[key];
                if (slot != 0)
                {
                    _denseChildren[key] = _children![slot - 1];
                }
            }

            _keys = null;
            _children = null;
            _index = null;
            _shape = ChildShape.Node256;
        }

        private Node RemoveNode256(byte key)
        {
            var removed = _denseChildren![key]
                ?? throw new InvalidOperationException("The requested child does not exist.");
            _denseChildren[key] = null;
            Count--;
            // Keep space between growth and shrink thresholds. Alternating
            // inserts and removals at a boundary should not reallocate every time.
            if (Count <= 36)
            {
                DemoteToNode48();
            }

            return removed;
        }

        private Node RemoveNode48(byte key)
        {
            var encodedSlot = _index![key];
            if (encodedSlot == 0)
            {
                throw new InvalidOperationException("The requested child does not exist.");
            }

            var slot = encodedSlot - 1;
            var removed = _children![slot]!;
            _index[key] = 0;
            _children![slot] = null;
            Count--;
            if (Count <= 12)
            {
                DemoteToSmall(16, ChildShape.Node16);
            }

            return removed;
        }

        private Node RemoveSmall(byte key)
        {
            var keys = _keys!;
            var children = _children!;
            var index = keys.AsSpan(0, Count).IndexOf(key);
            if (index < 0)
            {
                throw new InvalidOperationException("The requested child does not exist.");
            }

            var removed = children[index]!;
            Count--;
            if (index < Count)
            {
                Array.Copy(keys, index + 1, keys, index, Count - index);
                Array.Copy(children, index + 1, children, index, Count - index);
            }

            keys[Count] = default;
            children[Count] = null;
            if (_shape == ChildShape.Node16 && Count <= 3)
            {
                Array.Resize(ref _keys, 4);
                Array.Resize(ref _children, 4);
                _shape = ChildShape.Node4;
            }

            return removed;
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
