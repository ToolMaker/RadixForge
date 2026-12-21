namespace RadixForge.Tests;

[TestClass]
public sealed class BackgroundCompactionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [TestMethod]
    public async Task InFlight_RebasesRemovalsAndNewValuesWithoutLosingReaders()
    {
        using var gate = new BuildGate<int>(7);
        using var index = Seed(gate);
        index.Upsert(7, "snapshot");
        index.Remove(31);
        index.Upsert(600, "incoming");
        var pass = Pause(index, gate);
        try
        {
            Assert.AreSame(pass, index.CompactAsync());
            await Task.Run(() =>
            {
                Assert.IsFalse(index.Upsert(7, "edited twice"));
                Assert.IsTrue(index.Remove(600));
                Assert.IsTrue(index.TryAdd(31, "restored"));
                Assert.IsFalse(index.TryAdd(7, "wrong"));
                Assert.IsTrue(index.Remove(511));
                Assert.IsFalse(index.Remove(511));
                Assert.AreEqual(3, index.UpsertRange(new[] { (811, "temp"), (811, "last"), (812, "also last") }));
            }).WaitAsync(Timeout);
            await Task.Run(Verify).WaitAsync(Timeout);
            Assert.IsFalse(pass.IsCompleted);
        }
        finally
        {
            gate.Resume.Set();
            await pass.WaitAsync(Timeout);
        }

        Verify();
        Assert.IsGreaterThan(0, index.PendingMutationCount);
        await index.CompactAsync().WaitAsync(Timeout);
        Assert.AreEqual(0, index.PendingMutationCount);
        Verify();

        void Verify()
        {
            Assert.AreEqual(513, index.Count);
            Assert.IsFalse(index.TryGetText(511, out _));
            Assert.IsFalse(index.AnyContaining("incoming"));
            Assert.IsFalse(index.AnyContaining("snapshot"));
            Assert.IsFalse(index.AnyContaining("temp"));
            Assert.AreEqual("edited twice", index.TryGetText(7, out var text) ? text : null);
            Assert.AreEqual(31, index.FindContaining("restored").Single());
            CollectionAssert.AreEquivalent(new[] { 811, 812 }, index.FindContaining("last").ToArray());
            Assert.AreEqual(509, index.CountContaining("original"));
        }
    }

    [TestMethod]
    public async Task ConcurrentRequests_CoalesceIntoOneFollowUpWithoutLosingAnEqualKey()
    {
        using var gate = new BuildGate<string>("row-7", StringComparer.OrdinalIgnoreCase);
        using var index = new AdaptiveGramIndex<string>(Manual(), gate);
        index.UpsertRange(Enumerable.Range(0, 1024).Select(id => ($"row-{id}", "alpha")));
        index.Compact();
        index.Upsert("row-7", "snapshot");
        var first = Pause(index, gate);
        Task second;
        var replacement = new string("ROW-7".AsSpan());
        try
        {
            Assert.IsTrue(index.Remove("RoW-7"));
            Assert.IsTrue(index.TryAdd(replacement, "new"));
            second = index.CompactAsync();
            Assert.AreNotSame(first, second);
            Assert.AreSame(second, index.CompactAsync());
            Assert.AreSame(replacement, index.FindContaining("new").Single());
            index.Remove("row-10");
            index.Upsert("Row-11", "other");
            await Assert.ThrowsExactlyAsync<TaskCanceledException>(async () =>
                await second.WaitAsync(new CancellationToken(canceled: true)));
            Assert.IsFalse(second.IsCompleted);
        }
        finally
        {
            gate.Resume.Set();
        }

        await Task.WhenAll(first, second).WaitAsync(Timeout);
        Assert.AreSame(replacement, index.FindContaining("new").Single());
        Assert.AreEqual("Row-11", index.FindContaining("other").Single());
        Assert.IsFalse(index.AnyContaining("snapshot"));
        Assert.AreEqual(1023, index.Count);
        Assert.AreEqual(0, index.PendingMutationCount);
    }

    [TestMethod]
    public async Task Automatic_BackpressureWaitsOutsideLocksAndHonorsRangeAtomicity()
    {
        using var gate = new BuildGate<int>(7);
        using var index = new AdaptiveGramIndex<int>(new AdaptiveGramIndexOptions
        {
            AutomaticCompactionThreshold = 4,
            BackgroundMutationLimit = 3,
            CompactInBackground = true
        }, gate);
        index.UpsertRange(Enumerable.Range(0, 512).Select(i => (i, "original")));
        await index.CompactAsync().WaitAsync(Timeout);
        index.Upsert(7, "snapshot");
        gate.Arm();
        Task<int>? waiting = null;
        try
        {
            index.Upsert(8, "start");
            await gate.Started.Task.WaitAsync(Timeout);
            Assert.IsFalse(index.Upsert(7, "later"));
            Assert.IsTrue(index.Remove(99));
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiting = Task.Run(() =>
            {
                started.SetResult();
                return index.UpsertRange(new[] { (201, "pair"), (202, "pair") });
            });
            await started.Task.WaitAsync(Timeout);
            Assert.AreEqual(0, await Task.Run(() => index.CountContaining("pair")).WaitAsync(Timeout));
            Assert.AreEqual(1, index.CountContaining("later"));
            Assert.IsFalse(waiting.IsCompleted);
        }
        finally
        {
            gate.Resume.Set();
        }

        Assert.AreEqual(2, await waiting.WaitAsync(Timeout));
        await index.CompactAsync().WaitAsync(Timeout);
        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.AreEqual(511, index.Count);
        Assert.AreEqual(2, index.CountContaining("pair"));
        Assert.AreEqual(1, index.CountContaining("later"));
        Assert.AreEqual(1, index.CountContaining("start"));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ObsoletePass_CannotUndoClearOrExplicitCompact(bool clear)
    {
        using var gate = new BuildGate<int>(7);
        using var index = Seed(gate);
        index.Upsert(7, "snapshot");
        var obsolete = Pause(index, gate);
        Task latest;
        try
        {
            if (clear)
            {
                index.Clear();
            }
            else
            {
                index.Upsert(7, "newer");
                index.Compact();
            }

            index.Upsert(1, "latest");
            latest = index.CompactAsync();
            Assert.IsFalse(index.AnyContaining("snapshot"));
        }
        finally
        {
            gate.Resume.Set();
        }

        await Task.WhenAll(obsolete, latest).WaitAsync(Timeout);
        Assert.AreEqual(clear ? 1 : 512, index.Count);
        Assert.AreEqual(1, index.FindContaining("latest").Single());
        Assert.AreEqual(clear ? 0 : 1, index.CountContaining("newer"));
        Assert.AreEqual(0, index.PendingMutationCount);
    }

    [TestMethod]
    public async Task ClearSupersedesFailedSnapshotWithoutFaultingFreshWork()
    {
        using var gate = new BuildGate<int>(7) { FailOnResume = true };
        using var index = Seed(gate);
        index.Upsert(7, "obsolete");
        var obsolete = Pause(index, gate);
        Task fresh;
        try
        {
            index.Clear();
            index.Upsert(17, "current");
            fresh = index.CompactAsync();
        }
        finally
        {
            gate.Resume.Set();
        }

        await Task.WhenAll(obsolete, fresh).WaitAsync(Timeout);
        Assert.IsNull(index.LastBackgroundCompactionError);
        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.AreEqual(1, index.Count);
        Assert.AreEqual(17, index.FindContaining("current").Single());
    }

    [TestMethod]
    public async Task ComparerFailure_PreservesLiveChangesAndFaultsBothWaiters()
    {
        using var gate = new BuildGate<int>(7) { FailOnResume = true };
        using var index = Seed(gate);
        index.Upsert(7, "before failure");
        var pass = Pause(index, gate);
        Task next;
        try
        {
            index.Upsert(23, "during failure");
            next = index.CompactAsync();
        }
        finally
        {
            gate.Resume.Set();
        }

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pass.WaitAsync(Timeout));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => next.WaitAsync(Timeout));
        Assert.IsInstanceOfType<InvalidOperationException>(index.LastBackgroundCompactionError);
        Assert.AreEqual(2, index.CountContaining("failure"));
        Assert.AreEqual(4, index.PendingMutationCount);
        await index.CompactAsync().WaitAsync(Timeout);
        Assert.IsNull(index.LastBackgroundCompactionError);
        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.AreEqual(2, index.CountContaining("failure"));
    }

    [TestMethod]
    public async Task Disposal_RetiresBackgroundWorkAndReleasesQueuedCallers()
    {
        using var gate = new BuildGate<int>(7);
        using var index = Seed(gate);
        index.Upsert(7, "snapshot");
        var active = Pause(index, gate);
        index.Upsert(13, "newer");
        var queued = index.CompactAsync();
        var disposing = Task.Run(index.Dispose);
        try
        {
            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                try { _ = index.Count; return false; }
                catch (ObjectDisposedException) { return true; }
            }, Timeout));
        }
        finally
        {
            gate.Resume.Set();
        }

        await disposing.WaitAsync(Timeout);
        Assert.IsTrue(active.IsCanceled);
        Assert.IsTrue(queued.IsCanceled);
        Assert.ThrowsExactly<ObjectDisposedException>(() => { _ = index.CompactAsync(); });
        index.Dispose();
    }

    [TestMethod]
    public async Task DisabledAutomaticThreshold_RequiresAnExplicitRequest()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { BackgroundMutationLimit = 0 }));
        using var index = new AdaptiveGramIndex<int>(new AdaptiveGramIndexOptions
        {
            AutomaticCompactionThreshold = 0,
            CompactInBackground = true
        });
        Assert.IsTrue(index.CompactAsync().IsCompletedSuccessfully);
        index.UpsertRange(Enumerable.Range(0, 9000).Select(i => (i, "unchanged")));
        Assert.AreEqual(9000, index.PendingMutationCount);
        await index.CompactAsync().WaitAsync(Timeout);
        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.AreEqual(9000, index.CountContaining("unchanged"));
    }

    private static AdaptiveGramIndexOptions Manual() => new() { AutomaticCompactionThreshold = 0 };

    private static AdaptiveGramIndex<int> Seed(BuildGate<int> gate)
    {
        var index = new AdaptiveGramIndex<int>(Manual(), gate);
        index.UpsertRange(Enumerable.Range(0, 512).Select(i => (i, "original")));
        index.Compact();
        return index;
    }

    private static Task Pause<T>(AdaptiveGramIndex<T> index, BuildGate<T> gate) where T : notnull
    {
        gate.Arm();
        var pass = index.CompactAsync();
        if (!gate.Started.Task.Wait(Timeout))
        {
            gate.Resume.Set();
            Assert.Fail("The background build did not reach the comparer.");
        }

        return pass;
    }

    private sealed class BuildGate<T>(T trigger, IEqualityComparer<T>? comparer = null) : IEqualityComparer<T>, IDisposable
        where T : notnull
    {
        private int _armed;

        public ManualResetEventSlim Resume { get; } = new();
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool FailOnResume { get; init; }

        public void Arm() => Interlocked.Exchange(ref _armed, 1);
        public bool Equals(T? x, T? y) => (comparer ?? EqualityComparer<T>.Default).Equals(x, y);

        public int GetHashCode(T obj)
        {
            var equality = comparer ?? EqualityComparer<T>.Default;
            if (equality.Equals(obj, trigger) && Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Started.TrySetResult();
                if (!Resume.Wait(Timeout + Timeout)) throw new TimeoutException("Stalled test gate.");
                if (FailOnResume) throw new InvalidOperationException("Simulated comparer error.");
            }

            return equality.GetHashCode(obj);
        }

        public void Dispose() => Resume.Dispose();
    }
}
