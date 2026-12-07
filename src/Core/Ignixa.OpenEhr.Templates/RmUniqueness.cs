// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Templates;

/// <summary>Stage-local structural comparison for one unique OPT collection.</summary>
internal sealed class RmUniqueness
{
    private const int MaxDepth = 128;
    private readonly List<object> _seen = [];
    private readonly HashSet<object> _leftActive = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _rightActive = new(ReferenceEqualityComparer.Instance);
    private int _remaining = 100_000;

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
        if (--_remaining < 0 || depth >= MaxDepth)
        {
            return null;
        }

        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.GetType() != right.GetType())
        {
            return false;
        }

        if (left is string or Uri or bool or char or byte or int or long or float or double or decimal or Enum)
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
            if (left is IList leftList)
            {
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

            foreach (var attribute in type.Attributes)
            {
                var equal = Equal(attribute.Get(left), attribute.Get(right), depth + 1);
                if (equal != true)
                {
                    return equal;
                }
            }

            return true;
        }
        finally
        {
            _leftActive.Remove(left);
            _rightActive.Remove(right);
        }
    }

    private bool? EqualMaps(IDictionary left, IDictionary right, int depth)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        if ((_remaining -= right.Count) < 0)
        {
            return null;
        }

        // The typed RM uses string-keyed maps. Ignore insertion order and the CLR instance's comparer.
        var byKey = new Dictionary<string, object?>(right.Count, StringComparer.Ordinal);
        foreach (DictionaryEntry entry in right)
        {
            if (entry.Key is not string key)
            {
                return null;
            }

            byKey.Add(key, entry.Value);
        }

        foreach (DictionaryEntry entry in left)
        {
            if (entry.Key is not string key)
            {
                return null;
            }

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
