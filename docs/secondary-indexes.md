# Multi-value secondary indexes

Think of RadixForge as an in-memory index over records owned somewhere else.
The index does not replace your primary store and does not clone or freeze
indexed objects; it keeps strong references to the values you add.

## Indexing one property

```csharp
using RadixForge;

var peopleById = new Dictionary<int, Person>();
using var peopleByName = new RadixIndex<string, Person>(
    RadixKeyCodecs.Utf16OrdinalIgnoreCase,
    itemEqualityComparer: PersonIdComparer.Instance);

void AddPerson(Person person)
{
    peopleById.Add(person.Id, person);
    peopleByName.Add(person.Name, person);
}

IReadOnlyList<Person> ernies = peopleByName.FindExact<List<Person>>("ernie");
IReadOnlyList<Person> namesStartingWithEr = peopleByName.FindByPrefix<List<Person>>("er");
```

Multiple people may have the same name, which is why the result is a list and
why RadixForge is not modelled as `IDictionary<TKey,TValue>`.

## Updating an indexed property

Remove the old key/value relationship before adding the new one:

```csharp
void RenamePerson(Person person, string newName)
{
    var oldName = person.Name;
    peopleByName.Remove(oldName, person);
    person.Name = newName;
    peopleByName.Add(newName, person);
}
```

The index cannot observe object-property changes automatically. Keep mutation
of the primary store and its indexes behind one application service or unit of
work so they cannot silently diverge.

## Multiple indexes over one record set

```csharp
using var byName = new RadixIndex<string, Person>(
    RadixKeyCodecs.Utf16OrdinalIgnoreCase,
    itemEqualityComparer: PersonIdComparer.Instance);

using var byDepartment = new RadixIndex<string, Person>(
    RadixKeyCodecs.Utf16Ordinal,
    itemEqualityComparer: PersonIdComparer.Instance);

byName.Add(person.Name, person);
byDepartment.Add(person.DepartmentCode, person);
```

For large systems, consider indexing stable record IDs instead of full objects.
That makes object ownership explicit and can reduce unintended lifetime
retention.

## Adding a contains index

Use a separate adaptive gram index when a string property needs literal
contains lookup as well as exact or prefix lookup:

```csharp
using var namesByPrefix = new RadixIndex<string, int>(
    RadixKeyCodecs.Utf16Ordinal);
using var namesBySubstring = new AdaptiveGramIndex<int>();

namesByPrefix.Add(person.Name, person.Id);
namesBySubstring.Upsert(person.Id, person.Name);
```

An update removes and adds the radix key, but simply upserts the gram index:

```csharp
namesByPrefix.Remove(oldName, person.Id);
namesByPrefix.Add(newName, person.Id);
namesBySubstring.Upsert(person.Id, newName);
```

The owning store remains responsible for keeping both indexes consistent with
the persisted record. See [literal substring search](substring-search.md) for
compaction, query limits, and ID resolution.

## Equality and duplicates

The item equality comparer controls removal and buffered tombstone matching.
It should use a stable identity such as a database ID. Do not base it on a
mutable indexed property.

`Add(key, item)` always adds one occurrence. If accidental duplicates are not
allowed, enforce uniqueness in your owning layer before calling `Add`.

## Sorted result snapshots

An optional item comparer sorts snapshot results globally:

```csharp
using var byName = new RadixIndex<string, Person>(
    RadixKeyCodecs.Utf16OrdinalIgnoreCase,
    itemComparer: PersonByIdComparer.Instance,
    itemEqualityComparer: PersonIdComparer.Instance);
```

Sorting has a query cost and requires snapshot materialization. Omit the item
comparer when encoded-key traversal order and terminal insertion order are
sufficient.
