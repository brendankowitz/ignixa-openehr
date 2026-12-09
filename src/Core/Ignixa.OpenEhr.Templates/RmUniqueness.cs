// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Structural comparison for one unique OPT collection. Every comparison (prior-item pairs, recursively
/// visited objects, RM attributes, list elements) and every dictionary entry is also debited through the
/// walk's <c>spendWork</c>, which is positioned at the collection and observes cancellation. The
/// stage-local limit below still bounds a single collection's comparisons independently.
/// </summary>
internal sealed class RmUniqueness(Action<long> spendWork, int localLimit = 100_000)
{
    private const int MaxDepth = 128;
    private readonly List<object> _seen = [];
    private readonly HashSet<object> _leftActive = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _rightActive = new(ReferenceEqualityComparer.Instance);
    private int _remaining = localLimit;

    /// <returns>True for a distinct member, false for a duplicate, null when uniqueness cannot be proved.</returns>
    public bool? Add(object value)
    {
        foreach (var previous in _seen)
        {
            switch (Equal(previous, value, 0))
            {
                case true:
                    return false;
                case null:
                    return null;
            }
        }

        _seen.Add(value);
        return true;
    }

    private bool? Equal(object? left, object? right, int depth)
    {
        spendWork(1);
        if (--_remaining < 0 || depth >= MaxDepth)
        {
            return null;
        }

        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        (RmTypeInfo Left, RmTypeInfo Right)? intervalTypes = null;
        if (left.GetType() != right.GetType())
        {
            intervalTypes = CompatibleIntervalTypes(left, right);
            if (intervalTypes is null)
            {
                return false;
            }
        }

        if (left is string leftText && right is string rightText)
        {
            spendWork(Math.Max(TextWork.Units(leftText), TextWork.Units(rightText)));
            return string.Equals(leftText, rightText, StringComparison.Ordinal);
        }

        if (left is Uri leftUri && right is Uri rightUri)
        {
            spendWork(TextWork.Units(leftUri.OriginalString) + TextWork.Units(rightUri.OriginalString));
            return leftUri.Equals(rightUri);
        }

        if (left is bool or char or byte or int or long or float or double or decimal or Enum)
        {
            return left.Equals(right);
        }

        if (_leftActive.Contains(left) || _rightActive.Contains(right))
        {
            return null;
        }

        _leftActive.Add(left);
        _rightActive.Add(right);
        try
        {
            if (intervalTypes is { } closures)
            {
                return EqualAttributes(left, right, closures.Left, closures.Right, depth);
            }

            if (left is IList leftList)
            {
                if (left is Array && !left.GetType().IsSZArray)
                {
                    return null;
                }

                var rightList = (IList)right;
                if (leftList.Count != rightList.Count)
                {
                    return false;
                }

                for (var i = 0; i < leftList.Count; i++)
                {
                    var equal = Equal(leftList[i], rightList[i], depth + 1);
                    if (equal != true)
                    {
                        return equal;
                    }
                }

                return true;
            }

            if (left is IDictionary leftMap)
            {
                return EqualMaps(leftMap, (IDictionary)right, depth);
            }

            if (!RmTypeRegistry.TryGetByClrType(left.GetType(), out var type))
            {
                return null;
            }

            return EqualAttributes(left, right, type, type, depth);
        }
        finally
        {
            _leftActive.Remove(left);
            _rightActive.Remove(right);
        }
    }

    private static (RmTypeInfo Left, RmTypeInfo Right)? CompatibleIntervalTypes(object left, object right)
    {
        if (!RmTypeRegistry.TryGetByClrType(left.GetType(), out var leftType) || leftType.RmGenericName != "DV_INTERVAL"
            || !RmTypeRegistry.TryGetByClrType(right.GetType(), out var rightType) || rightType.RmGenericName != "DV_INTERVAL"
            || (!RmTypeConformance.ConformsTo(leftType, rightType.RmName) && !RmTypeConformance.ConformsTo(rightType, leftType.RmName)))
        {
            return null;
        }

        // A populated bound supplies the runtime type that the broader storage closure omits.
        // With no bound, preserve the distinction between declared closures.
        if (leftType.FindAttribute("lower")!.Get(left) is null && leftType.FindAttribute("upper")!.Get(left) is null)
        {
            return null;
        }

        return (leftType, rightType);
    }

    private bool? EqualAttributes(object left, object right, RmTypeInfo leftType, RmTypeInfo rightType, int depth)
    {
        foreach (var attribute in leftType.Attributes)
        {
            var rightAttribute = leftType == rightType ? attribute : rightType.FindAttribute(attribute.Name)!;
            var equal = Equal(attribute.Get(left), rightAttribute.Get(right), depth + 1);
            if (equal != true)
            {
                return equal;
            }
        }

        return true;
    }

    private bool? EqualMaps(IDictionary left, IDictionary right, int depth)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        // Local admission first: the local limit and its finding take precedence over the shared debit.
        if ((_remaining -= right.Count) < 0)
        {
            return null;
        }

        spendWork(right.Count);

        // The typed RM uses string-keyed maps. Ignore insertion order and the CLR instance's comparer.
        var byKey = new Dictionary<string, object?>(right.Count, StringComparer.Ordinal);
        foreach (DictionaryEntry entry in right)
        {
            if (entry.Key is not string key)
            {
                return null;
            }

            spendWork(TextWork.Units(key));
            byKey.Add(key, entry.Value);
        }

        foreach (DictionaryEntry entry in left)
        {
            if (entry.Key is not string key)
            {
                return null;
            }

            spendWork(TextWork.Units(key));
            if (!byKey.TryGetValue(key, out var value))
            {
                return false;
            }

            var equal = Equal(entry.Value, value, depth + 1);
            if (equal != true)
            {
                return equal;
            }
        }

        return true;
    }
}
