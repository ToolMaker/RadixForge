namespace RadixForge;

/// <summary>
/// Reports buffered values folded into or removed from the main radix tree.
/// </summary>
/// <param name="AddedCount">The number of pending values added.</param>
/// <param name="RemovedCount">The number of tombstoned values removed.</param>
public readonly record struct RadixIndexCompactionResult(
    int AddedCount,
    int RemovedCount);
