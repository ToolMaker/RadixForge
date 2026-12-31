// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge;

/// <summary>
/// Configures mutation and automatic-compaction behavior for a radix index.
/// </summary>
public sealed class RadixIndexOptions
{
    /// <summary>
    /// The default number of pending mutations that triggers compaction.
    /// </summary>
    public const int DefaultAutomaticCompactionThreshold = 4_096;

    /// <summary>
    /// Gets the default options instance.
    /// </summary>
    public static RadixIndexOptions Default { get; } = new();

    /// <summary>
    /// Gets the mutation strategy. Direct mode is the production default.
    /// </summary>
    public RadixIndexMutationMode MutationMode { get; init; } = RadixIndexMutationMode.Direct;

    /// <summary>
    /// Gets the combined pending-addition/removal count that triggers compaction
    /// in buffered mode. Zero disables automatic compaction.
    /// </summary>
    public int AutomaticCompactionThreshold { get; init; }
        = DefaultAutomaticCompactionThreshold;
}
