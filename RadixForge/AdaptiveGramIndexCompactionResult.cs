namespace RadixForge;

/// <summary>
/// Reports changes folded into a new immutable adaptive-gram segment.
/// </summary>
/// <param name="AddedCount">The number of newly indexed items.</param>
/// <param name="UpdatedCount">The number of committed items replaced by pending values.</param>
/// <param name="RemovedCount">The number of committed items removed without replacement.</param>
/// <param name="IndexedCount">The total number of visible items in the compacted segment.</param>
public readonly record struct AdaptiveGramIndexCompactionResult(
    int AddedCount,
    int UpdatedCount,
    int RemovedCount,
    int IndexedCount);
