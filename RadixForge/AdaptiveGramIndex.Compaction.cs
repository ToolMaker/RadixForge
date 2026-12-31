// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Numerics;
using System.Runtime.InteropServices;

namespace RadixForge;

public sealed partial class AdaptiveGramIndex<TItem>
    where TItem : notnull
{
    private sealed partial class Segment
    {
        public (Segment Replacement, AdaptiveGramIndexCompactionResult Result) Rebuild(
            Dictionary<TItem, string> pending, HiddenSlots hidden, int nextCount)
        {
            // Comparer equality alone can retain an obsolete item. Reuse a slot
            // only for the same object or for identifiers whose default equality
            // accounts for the entire value. A new key below rules out reuse.
            var interchangeable = (typeof(TItem) == typeof(int) || typeof(TItem) == typeof(long)
                || typeof(TItem) == typeof(Guid)) && ReferenceEquals(_itemSlots.Comparer, EqualityComparer<TItem>.Default);
            var reuse = nextCount == Count && (!typeof(TItem).IsValueType || interchangeable);
            var updated = 0;
            long incomingWindows = 0;
            foreach (var (item, text) in pending)
            {
                incomingWindows += Windows(text);
                if (_itemSlots.TryGetValue(item, out var slot))
                {
                    updated++;
                    reuse = reuse && (interchangeable || ReferenceEquals(item, _items[slot]));
                }
                else
                {
                    reuse = false;
                }
            }

            var result = new AdaptiveGramIndexCompactionResult(
                pending.Count - updated, updated, hidden.Count - updated, nextCount);

            if (Count >= 64 && nextCount >= 64)
            {
                var work = MeasureWork(pending.Count, incomingWindows, hidden, nextCount, reuse);
                if (work.PreferPatch(CompactionWork.MemoryHeadroom()))
                {
                    return (Patch(pending, hidden, nextCount, reuse, work.TargetWindows), result);
                }
            }

            var visible = new List<KeyValuePair<TItem, string>>(nextCount);
            CopyVisibleTo(visible, hidden);
            visible.AddRange(pending);
            return (Build(visible, _itemSlots.Comparer), result);
        }

        private static int Windows(string text) => Math.Max(0, text.Length - IndexedGramLength + 1);

        private CompactionWork MeasureWork(
            int additions, long incomingWindows, HiddenSlots hidden, int nextCount, bool reuse)
        {
            // A surviving tail row moved into a hole is both a removal and an
            // insertion. Only its position changes, so the total stays constant.
            long removed = 0;
            long moved = 0;
            var moves = 0;
            var common = Math.Min(nextCount, Count);
            foreach (var slot in hidden.ChangedSlots(common, Count))
            {
                var windows = Windows(_texts[slot]);
                if (slot < common || hidden.Contains(slot))
                {
                    removed += windows;
                }
                else
                {
                    moved += windows;
                    moves++;
                }
            }

            return new CompactionWork(
                nextCount, additions + (long)hidden.Count + 2L * moves,
                _windowCount, _windowCount - removed + incomingWindows,
                incomingWindows + removed + 2 * moved, _postings.Count, reuse);
        }

        private Segment Patch(
            Dictionary<TItem, string> pending, HiddenSlots hidden, int nextCount, bool reuse, long targetWindows)
        {
            var items = reuse ? _items : new TItem[nextCount];
            var texts = new string[nextCount];
            var common = Math.Min(Count, nextCount);
            if (!reuse)
            {
                Array.Copy(_items, items, common);
            }

            Array.Copy(_texts, texts, common);
            var slots = reuse ? _itemSlots : new Dictionary<TItem, int>(_itemSlots, _itemSlots.Comparer);
            var changes = new Dictionary<Trigram, Posting?>(_postings.Comparer);
            var words = (int)((nextCount + 63L) / 64L);

            // Remove all stale identities before reusing any slot. A replacement
            // can be a different object equal under the configured item comparer.
            foreach (var i in hidden.ChangedSlots(common, Count))
            {
                if (!reuse)
                {
                    slots.Remove(_items[i]);
                }

                var old = _texts[i].AsSpan();
                for (var offset = 0; offset <= old.Length - IndexedGramLength; offset++)
                {
                    changes.TryAdd(new Trigram(PackTrigram(old, offset)), null);
                }
            }

            // Fill holes in ascending order, first with the overlay, then any
            // live rows displaced from the tail of a shrinking segment.
            using var additions = pending.GetEnumerator();
            var tail = nextCount;
            // A removed maximum can leave a conservative upper bound until the next full build.
            var maxTextLength = _maxTextLength;
            foreach (var i in hidden.ChangedSlots(common, nextCount))
            {
                if (reuse)
                {
                    texts[i] = pending[items[i]];
                }
                else
                {
                    if (additions.MoveNext())
                    {
                        (items[i], texts[i]) = additions.Current;
                    }
                    else
                    {
                        while (hidden.Contains(tail))
                        {
                            tail++;
                        }

                        items[i] = _items[tail];
                        texts[i] = _texts[tail++];
                    }

                    slots.Add(items[i], i);
                }

                var text = texts[i].AsSpan();
                maxTextLength = Math.Max(maxTextLength, text.Length);
                Posting? singleton = null;
                for (var offset = 0; offset <= text.Length - IndexedGramLength; offset++)
                {
                    var gram = new Trigram(PackTrigram(text, offset));
                    ref var posting = ref CollectionsMarshal.GetValueRefOrAddDefault(changes, gram, out _);
                    Posting.Append(ref posting, ref singleton, i, words);
                }
            }

            var postings = ApplyPostingChanges(changes, hidden, nextCount, words);
            return new Segment(items, texts, slots, postings, targetWindows, maxTextLength);
        }

        private Dictionary<Trigram, Posting> ApplyPostingChanges(
            Dictionary<Trigram, Posting?> changes, HiddenSlots hidden, int nextCount, int words)
        {
            // All dense postings must cover the same slots. A change in document
            // count can also change the sparse/bitmap crossover for an untouched key.
            if (words != (Count + 63L) / 64L)
            {
                foreach (var (gram, posting) in _postings)
                {
                    if (posting.Dense is not null || posting.Count >= words * 2)
                    {
                        changes.TryAdd(gram, null);
                    }
                }
            }

            var postings = new Dictionary<Trigram, Posting>(_postings, _postings.Comparer);

            // A merged sparse list cannot exceed the bitmap crossover. Share
            // one temporary buffer across all grams instead of resizing every list.
            var scratch = new int[words * 2];
            int[]? flat = null;

            // A single interval replaces slots in place, appends new rows or
            // rewrites a suffix. Any live rows displaced from the old tail
            // require a regular merge because they also leave holes elsewhere.
            var interval = (First: 0, End: 0);
            if (hidden.Count == 0 && nextCount > Count)
            {
                interval = (Count, nextCount);
            }
            else if (hidden.IsInterval && (nextCount == Count || (hidden.End == Count && hidden.First <= nextCount)))
            {
                interval = (hidden.First, nextCount == Count ? hidden.End : Math.Max(Count, nextCount));
            }

            foreach (var (gram, added) in changes)
            {
                var next = Posting.Merge(
                    _postings.GetValueOrDefault(gram), added, hidden, nextCount, words, scratch, interval, ref flat);
                if (next is null)
                {
                    postings.Remove(gram);
                }
                else
                {
                    postings[gram] = next;
                }
            }

            return postings;
        }
    }

    private partial class Posting
    {
        // Keep at most one source array. Only the changed middle is private.
        // A later edit outside the same interval falls back to a flat list.
        private sealed class SharedPosting(int[] source, int first, int end, int left, int right, int[] middle)
            : Posting(middle, source.Length - (right - left) + middle.Length)
        {
            public int[] Source { get; } = source;
            public int First { get; } = first;
            public int End { get; } = end;
            public int Left { get; } = left;
            public int Right { get; } = right;
        }

        public Posting() { }

        private Posting(int[] middle, int count)
        {
            Sparse = middle;
            Count = count;
        }

        // Each call returns the entire next run. The ordinary posting has one
        // run, and a shared posting has at most three. No per-slot dispatch.
        public ReadOnlySpan<int> SparseRun(int offset)
        {
            if (this is SharedPosting parts)
            {
                if (offset < parts.Left)
                    return parts.Source.AsSpan(offset, parts.Left - offset);

                offset -= parts.Left;
                if (offset >= Sparse!.Length)
                    return parts.Source.AsSpan(parts.Right + (offset - Sparse.Length));
            }

            return Sparse.AsSpan(offset);
        }

        public int CountSparseInterval(int first, int end)
        {
            var count = 0;
            for (var i = 0; i < Count;)
            {
                var run = SparseRun(i);
                if (run[0] >= end)
                    break;

                if (run[^1] >= first)
                    count += LowerBound(run, end) - LowerBound(run, first);

                i += run.Length;
            }

            return count;
        }

        public void CopySparse(Span<int> destination, CancellationToken cancellationToken = default)
        {
            for (var i = 0; i < Count;)
            {
                var run = SparseRun(i);
                CopyInBlocks(run, destination[i..], cancellationToken);
                i += run.Length;
            }
        }

        private Posting? ShareInterval(Posting? added, (int First, int End) interval)
        {
            var source = Sparse!;
            if (this is SharedPosting parts)
            {
                if (parts.First < interval.First || parts.End > interval.End)
                    return null;

                source = parts.Source;
            }
            if (source.Length < 64)
            {
                return null;
            }

            var left = LowerBound(source, interval.First);
            var right = LowerBound(source, interval.End);
            // Retain at least three quarters of the source. Never link one patch
            // to another, and never retain old texts, key objects or segments.
            if (right - left > source.Length / 4)
            {
                return null;
            }

            if (left == right && added is null)
            {
                return new Posting { Count = source.Length, Sparse = source };
            }

            added?.TrimExcess();
            return new SharedPosting(source, interval.First, interval.End, left, right, added?.Sparse ?? []);
        }

        public static Posting? Merge(
            Posting? previous,
            Posting? added,
            HiddenSlots hidden,
            int limit,
            int wordCount,
            Span<int> scratch,
            (int First, int End) interval,
            ref int[]? flat)
        {
            if (previous is null)
            {
                added?.TrimExcess();
                return added;
            }

            // New slots and surviving slots are disjoint. Both lists are sorted.
            var upperBound = (long)previous.Count + (added?.Count ?? 0);
            if (previous.Sparse is not null && added?.Dense is null && upperBound < wordCount * 2)
            {
                if (interval.End > 0 && previous.ShareInterval(added, interval) is { } shared)
                {
                    return shared;
                }

                ReadOnlySpan<int> existing = previous.Sparse;
                if (previous is SharedPosting)
                {
                    flat ??= new int[wordCount * 2];
                    previous.CopySparse(flat);
                    existing = flat.AsSpan(0, previous.Count);
                }

                ReadOnlySpan<int> incoming = added is null ? default : added.Sparse.AsSpan(0, added.Count);
                var count = MergeSparse(existing, incoming, hidden, limit, scratch);
                if (count == 0)
                {
                    return null;
                }

                return count == previous.Count && existing.SequenceEqual(scratch[..count])
                    ? previous
                    : new Posting { Count = count, Sparse = scratch[..count].ToArray() };
            }

            return MergeBitmap(previous, added, hidden, limit, wordCount);
        }

        private static Posting? MergeBitmap(Posting previous, Posting? added, HiddenSlots hidden,
            int limit, int wordCount)
        {
            // Only the new posting is private to this rebuild. Its bitmap can
            // serve as the destination. Older segments must remain read-only.
            var bits = added?.Dense ?? new ulong[wordCount];
            if (previous.Dense is { } prior)
            {
                var wordsToCopy = Math.Min(wordCount, prior.Length);
                for (var i = 0; i < wordsToCopy; i++)
                {
                    bits[i] |= prior[i] & ~hidden.Word(i);
                }

                // Displaced tail slots can share the last word with live rows.
                if ((limit & 63) != 0)
                {
                    bits[^1] &= (1UL << (limit & 63)) - 1;
                }
            }
            else
            {
                for (var i = 0; i < previous.Count;)
                {
                    var run = previous.SparseRun(i);
                    foreach (var slot in run)
                    {
                        if (slot < limit && !hidden.Contains(slot))
                        {
                            bits[slot >> 6] |= 1UL << (slot & 63);
                        }
                    }

                    i += run.Length;
                }
            }

            if (added?.Sparse is { } incoming)
            {
                foreach (var slot in incoming.AsSpan(0, added.Count))
                {
                    bits[slot >> 6] |= 1UL << (slot & 63);
                }
            }

            return FromBitmap(bits);
        }

        private static Posting? FromBitmap(ulong[] bits)
        {
            var total = 0;
            foreach (var word in bits)
            {
                total += BitOperations.PopCount(word);
            }

            if (total == 0)
            {
                return null;
            }

            if (total >= bits.Length * 2)
            {
                return new Posting { Count = total, Dense = bits };
            }

            var ids = new int[total];
            var output = 0;
            for (var i = 0; i < bits.Length; i++)
            {
                var word = bits[i];
                while (word != 0)
                {
                    ids[output++] = (i << 6) + BitOperations.TrailingZeroCount(word);
                    word &= word - 1;
                }
            }

            return new Posting { Count = total, Sparse = ids };
        }

        private static int MergeSparse(ReadOnlySpan<int> existing, ReadOnlySpan<int> incoming,
            HiddenSlots hidden, int limit, Span<int> destination)
        {
            if (existing[^1] >= limit)
            {
                existing = existing[..LowerBound(existing, limit)];
            }

            // An append or a single changed interval can use bulk copies.
            // Growth can also introduce incoming slots beyond the old tail.
            if (hidden.Count == 0)
            {
                existing.CopyTo(destination);
                incoming.CopyTo(destination[existing.Length..]);
                return existing.Length + incoming.Length;
            }

            if (hidden.IsInterval)
            {
                var start = LowerBound(existing, hidden.First);
                var end = LowerBound(existing, hidden.End);
                var split = incoming.IsEmpty || incoming[^1] < hidden.End
                    ? incoming.Length
                    : LowerBound(incoming, hidden.End);
                existing[..start].CopyTo(destination);
                incoming[..split].CopyTo(destination[start..]);
                existing[end..].CopyTo(destination[(start + split)..]);
                incoming[split..].CopyTo(destination[(start + split + existing.Length - end)..]);
                return existing.Length - (end - start) + incoming.Length;
            }

            var count = 0;
            var read = 0;
            foreach (var slot in existing)
            {
                if (hidden.Contains(slot))
                {
                    continue;
                }

                while (read < incoming.Length && incoming[read] < slot)
                {
                    destination[count++] = incoming[read++];
                }

                destination[count++] = slot;
            }

            incoming[read..].CopyTo(destination[count..]);
            return count + incoming.Length - read;
        }

        private static int LowerBound(ReadOnlySpan<int> sorted, int value)
        {
            if (sorted.IsEmpty || sorted[0] >= value)
            {
                return 0;
            }

            if (sorted[^1] < value)
            {
                return sorted.Length;
            }

            var position = sorted.BinarySearch(value);
            return position < 0 ? ~position : position;
        }
    }
}
