// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge;

/// <summary>
/// Describes lower and upper key bounds for an ordered radix query.
/// </summary>
/// <remarks>
/// Ordering is defined by the lexicographic byte order produced by the
/// <see cref="IRadixKeyCodec{TKey}" /> configured on the index.
/// </remarks>
/// <typeparam name="TKey">The caller-facing key type.</typeparam>
public readonly struct RadixKeyRange<TKey> : IEquatable<RadixKeyRange<TKey>>
    where TKey : notnull
{
    private readonly TKey? _lowerBound;
    private readonly TKey? _upperBound;

    internal RadixKeyRange(
        bool hasLowerBound,
        TKey? lowerBound,
        bool includeLowerBound,
        bool hasUpperBound,
        TKey? upperBound,
        bool includeUpperBound)
    {
        HasLowerBound = hasLowerBound;
        _lowerBound = lowerBound;
        IncludeLowerBound = hasLowerBound && includeLowerBound;
        HasUpperBound = hasUpperBound;
        _upperBound = upperBound;
        IncludeUpperBound = hasUpperBound && includeUpperBound;
    }

    /// <summary>Gets whether the range has a lower key bound.</summary>
    public bool HasLowerBound { get; }

    /// <summary>Gets whether a present lower bound is inclusive.</summary>
    public bool IncludeLowerBound { get; }

    /// <summary>Gets whether the range has an upper key bound.</summary>
    public bool HasUpperBound { get; }

    /// <summary>Gets whether a present upper bound is inclusive.</summary>
    public bool IncludeUpperBound { get; }

    /// <summary>Gets the lower key bound.</summary>
    /// <exception cref="InvalidOperationException">The range has no lower bound.</exception>
    public TKey LowerBound => HasLowerBound
        ? _lowerBound!
        : throw new InvalidOperationException("The range does not have a lower bound.");

    /// <summary>Gets the upper key bound.</summary>
    /// <exception cref="InvalidOperationException">The range has no upper bound.</exception>
    public TKey UpperBound => HasUpperBound
        ? _upperBound!
        : throw new InvalidOperationException("The range does not have an upper bound.");

    /// <inheritdoc />
    public bool Equals(RadixKeyRange<TKey> other)
    {
        var comparer = EqualityComparer<TKey>.Default;
        return HasLowerBound == other.HasLowerBound
            && (!HasLowerBound || comparer.Equals(_lowerBound!, other._lowerBound!))
            && IncludeLowerBound == other.IncludeLowerBound
            && HasUpperBound == other.HasUpperBound
            && (!HasUpperBound || comparer.Equals(_upperBound!, other._upperBound!))
            && IncludeUpperBound == other.IncludeUpperBound;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
        => obj is RadixKeyRange<TKey> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(HasLowerBound);
        if (HasLowerBound)
        {
            hash.Add(_lowerBound!, EqualityComparer<TKey>.Default);
        }

        hash.Add(IncludeLowerBound);
        hash.Add(HasUpperBound);
        if (HasUpperBound)
        {
            hash.Add(_upperBound!, EqualityComparer<TKey>.Default);
        }

        hash.Add(IncludeUpperBound);
        return hash.ToHashCode();
    }

    /// <summary>Returns whether two ranges describe identical bounds.</summary>
    public static bool operator ==(
        RadixKeyRange<TKey> left,
        RadixKeyRange<TKey> right)
        => left.Equals(right);

    /// <summary>Returns whether two ranges describe different bounds.</summary>
    public static bool operator !=(
        RadixKeyRange<TKey> left,
        RadixKeyRange<TKey> right)
        => !left.Equals(right);
}

/// <summary>Creates strongly typed ranges with inferred key types.</summary>
public static class RadixKeyRange
{
    /// <summary>Creates an unbounded range containing every encoded key.</summary>
    public static RadixKeyRange<TKey> All<TKey>()
        where TKey : notnull
        => default;

    /// <summary>Creates a range with independently inclusive or exclusive bounds.</summary>
    public static RadixKeyRange<TKey> Between<TKey>(
        TKey lowerBound,
        TKey upperBound,
        bool includeLowerBound = true,
        bool includeUpperBound = true)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(lowerBound);
        ArgumentNullException.ThrowIfNull(upperBound);
        return new RadixKeyRange<TKey>(
            hasLowerBound: true,
            lowerBound,
            includeLowerBound,
            hasUpperBound: true,
            upperBound,
            includeUpperBound);
    }

    /// <summary>Creates a range containing keys greater than the bound.</summary>
    public static RadixKeyRange<TKey> GreaterThan<TKey>(TKey lowerBound)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(lowerBound);
        return new RadixKeyRange<TKey>(
            hasLowerBound: true,
            lowerBound,
            includeLowerBound: false,
            hasUpperBound: false,
            upperBound: default,
            includeUpperBound: false);
    }

    /// <summary>Creates a range containing keys greater than or equal to the bound.</summary>
    public static RadixKeyRange<TKey> GreaterThanOrEqual<TKey>(TKey lowerBound)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(lowerBound);
        return new RadixKeyRange<TKey>(
            hasLowerBound: true,
            lowerBound,
            includeLowerBound: true,
            hasUpperBound: false,
            upperBound: default,
            includeUpperBound: false);
    }

    /// <summary>Creates a range containing keys less than the bound.</summary>
    public static RadixKeyRange<TKey> LessThan<TKey>(TKey upperBound)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(upperBound);
        return new RadixKeyRange<TKey>(
            hasLowerBound: false,
            lowerBound: default,
            includeLowerBound: false,
            hasUpperBound: true,
            upperBound,
            includeUpperBound: false);
    }

    /// <summary>Creates a range containing keys less than or equal to the bound.</summary>
    public static RadixKeyRange<TKey> LessThanOrEqual<TKey>(TKey upperBound)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(upperBound);
        return new RadixKeyRange<TKey>(
            hasLowerBound: false,
            lowerBound: default,
            includeLowerBound: false,
            hasUpperBound: true,
            upperBound,
            includeUpperBound: true);
    }
}
