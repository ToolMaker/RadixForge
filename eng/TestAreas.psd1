# Module boundaries for local changes. Tests use Class.Method patterns. The
# selector expands these against the actual MSTest methods, including data rows.
@{
    Results = @{
        Files = 'ResultCollection.cs'
        Tests = 'ResultCollectionTests.*', 'ResultCollectionAnalyzerTests.*'
    }
    Background = @{
        Files = 'AdaptiveGramIndex.Background.cs'
        Tests = @(
            'BackgroundCompactionTests.*'
            'CompactionPolicyTests.SharedSuffix_*'
            'CompactionPolicyTests.ConsecutiveEdits_*'
            'QueryAndMutationRegressionTests.PostingComparer_*'
            'QueryAndMutationRegressionTests.LongerPendingText_*'
        )
    }
    Policy = @{
        Files = 'AdaptiveGramIndex.Planning.cs'
        Tests = 'CompactionPolicyTests.*', 'IncrementalCompactionTests.*'
    }
    Compaction = @{
        Files = 'AdaptiveGramIndex.Compaction.cs', 'AdaptiveGramIndexCompactionResult.cs'
        Includes = 'Background', 'Policy'
        Tests = @(
            'AdaptiveGramIndexTests.*Compact*'
            'AdaptiveGramIndexTests.RandomizedMutations_*'
            'AdaptiveGramIndexTests.ConcurrentReaders*'
            'PostingAndRangeRegressionTests.SparseAndDensePostings_*'
            'PostingAndRangeRegressionTests.BulkCompaction_*'
            'QueryAndMutationRegressionTests.RepeatedBuilds_*'
            'QueryAndMutationRegressionTests.SharedSingletons_*'
            'QueryAndMutationRegressionTests.IdentityReuse_*'
            'QueryAndMutationRegressionTests.UnevenSparseLists_*'
            'QueryAndMutationRegressionTests.FailedReplacement_*'
        )
    }
    Substring = @{
        Files = 'AdaptiveGramIndex.cs', 'AdaptiveGramIndexOptions.cs'
        Includes = 'Compaction'
        Tests = @(
            'AdaptiveGramIndexTests.*'
            'PostingAndRangeRegressionTests.Trigrams_*'
            'PostingAndRangeRegressionTests.Overlay_*'
            'PostingAndRangeRegressionTests.LongerQueries_*'
            'PostingAndRangeRegressionTests.ExactAndEmptyCountPaths_*'
            'QueryAndMutationRegressionTests.Capacity_*'
            'QueryAndMutationRegressionTests.SampledQueries_*'
            'QueryAndMutationRegressionTests.RepeatedWindows*'
            'QueryAndMutationRegressionTests.ThreeOverlappingWindows_*'
            'QueryAndMutationRegressionTests.LongSparse*'
            'QueryAndMutationRegressionTests.LongDocumentScan_*'
        )
    }
    # These narrower rules apply only to isolated method-body edits in known files.
    Prefix = @{
        Members = 'RadixIndex.*ByPrefix', 'RadixIndex.SlicePrefix', 'RadixIndex.ValidatePrefixLength', 'AdaptiveRadixTree.FindPrefixNode'
        Tests = @(
            'ResultCollectionTests.*'
            'StringRadixIndexTests.*Prefix*'
            'RadixIndexTests.*Prefix*'
            'RadixIndexTests.Visitor_*'
            'RadixIndexStressTests.RandomizedOperations_*'
            'RadixIndexTests.OrdinalIgnoreCaseCodec_*'
        )
    }
    Batch = @{
        Members = 'RadixIndex.AddRange', 'RadixIndex.AddRangeCore'
        Tests = @(
            'StringRadixIndexTests.AddRange_*'
            'RadixIndexStressTests.AddRange_*'
            'RadixIndexStressTests.BatchBuffers_*'
            'RadixIndexTests.InvalidCodecLength*'
            'RadixIndexStressTests.ConcurrentReadersWritersAndCompaction_*'
        )
    }
    Search = @{
        Members = @(
            'AdaptiveGramIndex.*Containing', 'AdaptiveGramIndex.SearchVisibleCore'
            'Segment.Search*', 'Segment.Scan', 'Segment.CountScan', 'Segment.CompactDistinct'
            'Segment.IntersectSortedInPlace', 'Segment.FilterDenseInPlace'
            'Segment.EmitIfMatched', 'Segment.GetDistinctGrams'
        )
        Tests = @(
            'ResultCollectionTests.*'
            'AdaptiveGramIndexTests.*Containing*'
            'AdaptiveGramIndexTests.Cancellation_*'
            'AdaptiveGramIndexTests.RandomizedMutations_*'
            'AdaptiveGramIndexTests.ConcurrentReaders*'
            'AdaptiveGramIndexTests.InvalidArguments*'
            'AdaptiveGramIndexTests.Dispose_*'
            'CompactionPolicyTests.SelectiveQueries_*'
            'PostingAndRangeRegressionTests.Trigrams_*'
            'PostingAndRangeRegressionTests.LongerQueries_*'
            'PostingAndRangeRegressionTests.ExactAndEmptyCountPaths_*'
            'QueryAndMutationRegressionTests.LongerPendingText_*'
            'QueryAndMutationRegressionTests.SampledQueries_*'
            'QueryAndMutationRegressionTests.RepeatedWindows*'
            'QueryAndMutationRegressionTests.UnevenSparseLists_*'
            'QueryAndMutationRegressionTests.ThreeOverlappingWindows_*'
            'QueryAndMutationRegressionTests.LongSparse*'
            'QueryAndMutationRegressionTests.LongDocumentScan_*'
        )
    }
    Range = @{
        Members = @(
            'RadixIndex.*InRange', 'RadixIndex.*VisibleRange', 'RadixIndex.FindRangeSnapshot*'
            'RadixIndex.GetRangeCount', 'RadixIndex.ValidateEncodedRange', 'RadixIndex.VisitTreeRange'
            'AdaptiveRadixTree.*InRange', 'AdaptiveRadixTree.CountBefore'
        )
        Files = 'RadixKeyRange.cs'
        Tests = @(
            'ResultCollectionTests.*'
            'RadixIndexRangeTests.*'
            'PostingAndRangeRegressionTests.RangeRanks_*'
            'PostingAndRangeRegressionTests.WideBranches_*'
        )
    }
    CaseFolding = @{
        Files = 'OrdinalStringKeyNormalizer.cs'
        Tests = '*.*IgnoreCase*'
    }
    Radix = @{
        Files = @(
            'RadixIndex.cs', 'AdaptiveRadixTree.cs', 'RadixIndexOptions.cs'
            'RadixIndexMutationMode.cs', 'RadixIndexCompactionResult.cs'
            'RadixValueMultiset.cs', 'RadixEncodedKeyBuffer.cs'
        )
        Includes = 'Range', 'CaseFolding'
        Tests = @(
            'ResultCollectionTests.*'
            'RadixIndexTests.*'
            'StringRadixIndexTests.*'
            'RadixIndexStressTests.*'
            'QueryAndMutationRegressionTests.BufferedCapacity_*'
        )
    }
    Codecs = @{
        Files = 'IRadixKeyCodec.cs', 'RadixKeyCodecs.cs'
        Includes = 'Radix'
        Tests = 'PostingAndRangeRegressionTests.OrdinalEncoding_*'
    }
    # Build metadata affects both families. Keep ordinary checks short and
    # always exercise both, leaving exhaustive validation to package builds.
    Shared = @{
        Tests = @(
            'ResultCollectionTests.*'
            'AdaptiveGramIndexTests.RandomizedMutations_*'
            'RadixIndexStressTests.RandomizedOperations_*'
            'RadixIndexRangeTests.RandomizedRanges_*'
            'StringRadixIndexTests.FindExact_WhenOrdinalIgnoreCase_MatchesGreek*'
            'BackgroundCompactionTests.InFlight_*'
        )
    }
}
