# Concurrency and query shapes

Each `RadixIndex<TKey,TItem>` uses one `ReaderWriterLockSlim`. Multiple readers
can proceed concurrently; mutation and compaction take the write lock.

## Choose the query shape deliberately

| Need | API | Result ownership | Key tradeoff |
|---|---|---|---|
| Number of matches | `CountExact`, `CountByPrefix` | integer | No result collection |
| Ordinary application result | `FindExact`, `FindByPrefix` | stable snapshot | Fills the requested collection with the matched values |
| Hot aggregate or streaming callback | `VisitExact`, `VisitByPrefix` | callback | Direct fast path avoids a result collection |
| Controlled lazy iteration | `EnumerateExact`, `EnumerateByPrefix` | lock-held iterator | Read lock lives until completion/disposal |

## Snapshots are the safe default

```csharp
IReadOnlyList<Customer> snapshot = index.FindByPrefix<List<Customer>>("Al");

// Later index mutation does not change which references are in the snapshot.
index.Add("Alice", anotherCustomer);
```

The objects referenced by a snapshot can still be mutable. RadixForge protects
its structure, not your value objects.

## Visitors for hot paths

```csharp
var totalBalance = 0m;
index.VisitByPrefix("customer/", customer =>
{
    totalBalance += customer.Balance;
});
```

In direct mode without an item comparer, visitor traversal avoids a result
collection and the callback runs while the read lock is held. Keep that
callback short and do not mutate the same index from it. Buffered mode and an
item comparer require a visible snapshot first; callbacks then run after the
lock is released.

Do not write code whose correctness depends on which visitor path is selected.
A callback should remain safe if options change.

## Lazy enumeration

```csharp
foreach (var customer in index.EnumerateByPrefix("Al"))
{
    Process(customer);
}
```

Lazy enumeration holds the read lock until enumeration completes or the
enumerator is disposed. A long-running loop can delay writers. Prefer a
snapshot unless avoiding the result list is worth that lock lifetime and the
caller tightly controls iteration.

## Comparers and codecs

RadixForge may invoke codecs and item comparers from concurrent operations.
They must be thread-safe and stable. Changing equality or ordering behavior
while values are indexed invalidates removal and ordering assumptions.
