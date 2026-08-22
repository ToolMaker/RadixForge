namespace RadixForge;

/// <summary>
/// Controls where radix-index write operations are applied.
/// </summary>
public enum RadixIndexMutationMode
{
    /// <summary>
    /// Writes use pending add/remove trees and are folded into the main tree by
    /// automatic or explicit compaction.
    /// </summary>
    Buffered = 0,

    /// <summary>
    /// Writes mutate the main tree immediately. This is the recommended mode for
    /// steady-state workloads.
    /// </summary>
    Direct = 1
}
