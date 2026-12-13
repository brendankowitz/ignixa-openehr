// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Deep value equality of RM values, used to merge identical writes to one openEHR singleton: registered RM types
/// compare member by member, lists element by element, other values by <see cref="object.Equals(object?)"/> (strings
/// ordinally). Values of different CLR types, and graphs nested deeper than the RM serializers allow, are unequal.
/// </summary>
internal static class RmValueEquality
{
    private const int MaxDepth = 64;

    public static bool Equal(object? left, object? right) => Equal(left, right, 0);

    private static bool Equal(object? left, object? right, int depth)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.GetType() != right.GetType() || depth > MaxDepth)
        {
            return false;
        }

        if (left is string text)
        {
            return string.Equals(text, (string)right, StringComparison.Ordinal);
        }

        if (Rm.RmTypeRegistry.TryGetByClrType(left.GetType(), out var type) && !type.IsEnumeration)
        {
            return type.Attributes.All(attribute => Equal(attribute.Get(left), attribute.Get(right), depth + 1));
        }

        if (left is IDictionary leftEntries)
        {
            var rightEntries = (IDictionary)right;
            return leftEntries.Count == rightEntries.Count
                && leftEntries.Keys.Cast<object>().All(key => rightEntries.Contains(key) && Equal(leftEntries[key], rightEntries[key], depth + 1));
        }

        if (left is IList leftItems)
        {
            var rightItems = (IList)right;
            if (leftItems.Count != rightItems.Count)
            {
                return false;
            }

            for (var i = 0; i < leftItems.Count; i++)
            {
                if (!Equal(leftItems[i], rightItems[i], depth + 1))
                {
                    return false;
                }
            }

            return true;
        }

        return left.Equals(right);
    }
}
