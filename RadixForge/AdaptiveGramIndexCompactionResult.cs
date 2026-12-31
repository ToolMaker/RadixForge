// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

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
