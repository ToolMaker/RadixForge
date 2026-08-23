namespace RadixForge;

/// <summary>
/// Configures mutation compaction and broad-query planning for an
/// <see cref="AdaptiveGramIndex{TItem}" />.
/// </summary>
public sealed class AdaptiveGramIndexOptions
{
    /// <summary>The default number of pending overlay entries that triggers compaction.</summary>
    public const int DefaultAutomaticCompactionThreshold = 4_096;

    /// <summary>The default candidate-density point at which a direct scan is preferred.</summary>
    public const double DefaultScanFallbackRatio = 0.65d;

    /// <summary>Gets a reusable instance containing the default settings.</summary>
    public static AdaptiveGramIndexOptions Default { get; } = new();

    /// <summary>
    /// Gets the combined pending-addition and tombstone count that triggers
    /// compaction. Zero disables automatic compaction; it does not limit capacity.
    /// </summary>
    public int AutomaticCompactionThreshold { get; init; }
        = DefaultAutomaticCompactionThreshold;

    /// <summary>
    /// Gets the fraction of committed values that may remain after gram
    /// intersection before the query planner uses an ordinal scan instead. The
    /// value must be greater than zero and at most one.
    /// </summary>
    public double ScanFallbackRatio { get; init; } = DefaultScanFallbackRatio;
}
