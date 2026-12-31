// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge;

/// <summary>
/// Reports buffered values folded into or removed from the main radix tree.
/// </summary>
/// <param name="AddedCount">The number of pending values added.</param>
/// <param name="RemovedCount">The number of tombstoned values removed.</param>
public readonly record struct RadixIndexCompactionResult(
    int AddedCount,
    int RemovedCount);
