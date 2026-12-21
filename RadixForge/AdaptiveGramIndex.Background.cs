namespace RadixForge;

public sealed partial class AdaptiveGramIndex<TItem>
    where TItem : notnull
{
    private readonly bool _automaticBackground;
    private readonly int _backgroundMutationLimit;
    private BackgroundPass? _background;
    private Exception? _lastBackgroundError;

    /// <summary>
    /// Gets the last background build failure. The visible index remains usable.
    /// A successful compact or a clear resets this value.
    /// </summary>
    public Exception? LastBackgroundCompactionError => Volatile.Read(ref _lastBackgroundError);

    /// <summary>
    /// Requests a background compact covering all mutations visible at the time of the call.
    /// Concurrent requests share at most one current and one follow-up pass. Later changes
    /// remain immediately visible. Use <see cref="Task.WaitAsync(CancellationToken)"/> to
    /// cancel just the caller's wait without cancelling shared work.
    /// </summary>
    /// <returns>A task that completes after publication or supersession, faults on a
    /// build failure, or is canceled if the index is disposed while work is outstanding.</returns>
    public Task CompactAsync()
    {
        ThrowIfDisposed();
        _lock.EnterWriteLock();
        try
        {
            ThrowIfDisposed();
            if (_background is { } current)
            {
                // A queued capture includes the current visible state. Once taken, it
                // covers the request only if no writer has changed that state since.
                if (current.Changes is null ||
                    (current.Changes.Count == 0 && ReferenceEquals(current.Source, _main)))
                {
                    return current.Completion.Task;
                }

                current.Next ??= new BackgroundPass();
                return current.Next.Completion.Task;
            }

            return _delta.Count == 0 && _tombstones.Count == 0
                ? Task.CompletedTask
                : StartBackgroundPass().Completion.Task;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    // Every field of a pass is protected by the index lock. Only the worker uses
    // the private copy of the captured data. No callback runs inside publication.
    private sealed class BackgroundPass
    {
        public TaskCompletionSource Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Segment? Source { get; set; }
        public List<TItem>? Changes { get; set; }
        public int Admitted { get; set; }
        public BackgroundPass? Next { get; set; }
    }

    private BackgroundPass StartBackgroundPass()
    {
        var pass = new BackgroundPass();
        _background = pass;
        if (!ThreadPool.UnsafeQueueUserWorkItem(static index => index.BuildInBackground(), this, preferLocal: false))
        {
            _background = null;
            FailPass(pass, new InvalidOperationException("Could not queue index compaction."));
        }

        return pass;
    }

    private void RecordChange(TItem item)
    {
        if (_background is { } pass)
        {
            pass.Admitted++;
            pass.Changes?.Add(item);
        }
    }

    private bool AutomaticBuildDue =>
        _automaticBackground && _automaticCompactionThreshold > 0 &&
        _delta.Count + (long)_tombstones.Count >= _automaticCompactionThreshold;

    private void ScheduleIfNeeded()
    {
        if (_background is null && AutomaticBuildDue)
        {
            StartBackgroundPass();
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Thread pool boundary. Forward comparer and construction errors to the requesting task.")]
    private void BuildInBackground()
    {
        while (true)
        {
            // There is just one worker for this index. Only it can retire a pass.
            var pass = _background!;
            Exception? error = null;
            try
            {
                BuildPass(pass);
            }
            catch (Exception exception)
            {
                // A failed rebuild need not undo writes. All of them still live in
                // the canonical overlay, which was never detached from the reader.
                error = exception;
            }

            _lock.EnterWriteLock();
            try
            {
                // A clear or synchronous rebuild may have already superseded
                // a failed snapshot. Its error must not poison the new state
                // or prevent the next request from capturing that state.
                if (error is not null && pass.Source is { } source && !ReferenceEquals(source, _main))
                {
                    error = null;
                }

                if (error is not null)
                {
                    FailPass(pass, error);
                }
                else if (_disposed != 0)
                {
                    pass.Completion.TrySetCanceled();
                }
                else
                {
                    pass.Completion.TrySetResult();
                }

                if (_disposed != 0 || error is not null)
                {
                    if (pass.Next is { } next)
                    {
                        if (error is not null)
                        {
                            FailPass(next, error);
                        }
                        else
                        {
                            next.Completion.TrySetCanceled();
                        }
                    }

                    _background = null;
                    return;
                }

                _background = pass.Next ?? (AutomaticBuildDue ? new BackgroundPass() : null);
                if (_background is null)
                {
                    return;
                }
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }
    }

    private void FailPass(BackgroundPass pass, Exception error)
    {
        Volatile.Write(ref _lastBackgroundError, error);
        pass.Completion.TrySetException(error);
        // An automatic request can legitimately have no waiter.
        _ = pass.Completion.Task.Exception;
    }

    private void BuildPass(BackgroundPass pass)
    {
        Segment source;
        Dictionary<TItem, string> captured;
        HiddenSlots hidden;
        int visible;
        using (var capture = new WriterReservation(_lock))
        {
            pass.Source = _main;
            pass.Changes = [];
            if (_disposed != 0 || (_delta.Count == 0 && _tombstones.Count == 0))
            {
                return;
            }

            source = _main;
            captured = new Dictionary<TItem, string>(_delta, _itemEqualityComparer);
            hidden = _tombstones.Snapshot();
            visible = _count;
        }

        // No lock, including the upgradeable writer reservation, is held here.
        var (replacement, _) = source.Rebuild(captured, hidden, visible);
        using var publish = new WriterReservation(_lock);
        if (_disposed != 0 || !ReferenceEquals(source, _main))
        {
            // Clear or a synchronous compact has already superseded this snapshot.
            return;
        }

        Dictionary<TItem, string>? remaining = null;
        HiddenSlots? masked = null;
        if (pass.Changes.Count != 0)
        {
            // Rebase by identity. A slot may have moved during a resize. Reading
            // the actual live dictionary also preserves the exact pending key
            // object when a comparer regards several representations as equal.
            var touched = new HashSet<TItem>(pass.Changes, _itemEqualityComparer);
            remaining = new Dictionary<TItem, string>(touched.Count, _itemEqualityComparer);
            masked = new HiddenSlots();
            foreach (var key in touched)
            {
                if (replacement.TryGetSlot(key, out var slot))
                {
                    masked.Add(slot, replacement.Count);
                }
            }

            foreach (var (item, text) in _delta)
            {
                if (touched.Contains(item))
                {
                    remaining.Add(item, text);
                }
            }
        }

        _lock.EnterWriteLock();
        try
        {
            if (remaining is null)
            {
                ResetOverlay();
            }
            else
            {
                _delta = remaining;
                _tombstones = masked!;
            }

            _main = replacement;
            Volatile.Write(ref _lastBackgroundError, null);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }
}
