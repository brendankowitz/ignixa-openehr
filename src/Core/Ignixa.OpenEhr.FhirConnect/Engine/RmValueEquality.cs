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
internal sealed class RmValueEquality
{
    private const int MaxDepth = 64;

    private static readonly IEqualityComparer<(object Left, object Right)> PairIdentity =
        EqualityComparer<(object Left, object Right)>.Create(
            (x, y) => ReferenceEquals(x.Left, y.Left) && ReferenceEquals(x.Right, y.Right),
            pair => HashCode.Combine(ReferenceEqualityComparer.Instance.GetHashCode(pair.Left), ReferenceEqualityComparer.Instance.GetHashCode(pair.Right)));

    private readonly Dictionary<(object, object), int> _heights = new(PairIdentity);
    private readonly Func<int, bool> _charge;

    private RmValueEquality(Func<int, bool> charge) => _charge = charge;

    // A failed charge stops comparison before inspecting that pair; the caller owns the latched work budget.
    public static bool Equal(object left, object right, Func<int, bool> charge) =>
        charge(1) && (ReferenceEquals(left, right) || new RmValueEquality(charge).Compare(left, right, 0) is not null);

    // Height counts non-identical pairs: an identical reference needs no descent or depth check.
    // Cache only completed comparisons (a cycle still hits MaxDepth), including their height so reaching a
    // cached pair by a longer route cannot bypass the depth limit. Null means unequal or out of work.
    private int? Compare(object? left, object? right, int depth)
    {
        if (ReferenceEquals(left, right))
        {
            return -1;
        }

        if (left is null || right is null || left.GetType() != right.GetType() || depth > MaxDepth)
        {
            return null;
        }

        if (left is string text)
        {
            var other = (string)right;
            return text.Length == other.Length && _charge(PlanTextWork.AdditionalUnits(text))
                && string.Equals(text, other, StringComparison.Ordinal) ? 0 : null;
        }

        if (_heights.TryGetValue((left, right), out var height))
        {
            return depth + height <= MaxDepth ? height : null;
        }

        height = 0;
        if (Rm.RmTypeRegistry.TryGetByClrType(left.GetType(), out var type) && !type.IsEnumeration)
        {
            foreach (var attribute in type.Attributes)
            {
                if (!_charge(1) || !MatchChild(attribute.Get(left), attribute.Get(right)))
                {
                    return null;
                }
            }
        }
        else if (left is IDictionary leftEntries)
        {
            var rightEntries = (IDictionary)right;
            if (leftEntries.Count != rightEntries.Count)
            {
                return null;
            }

            foreach (var key in leftEntries.Keys)
            {
                if (!_charge(1) || !rightEntries.Contains(key) || !MatchChild(leftEntries[key], rightEntries[key]))
                {
                    return null;
                }
            }
        }
        else if (left is IList leftItems)
        {
            var rightItems = (IList)right;
            if (leftItems.Count != rightItems.Count)
            {
                return null;
            }

            for (var i = 0; i < leftItems.Count; i++)
            {
                if (!_charge(1) || !MatchChild(leftItems[i], rightItems[i]))
                {
                    return null;
                }
            }
        }
        else
        {
            return left.Equals(right) ? 0 : null;
        }

        _heights.Add((left, right), height);
        return height;

        bool MatchChild(object? a, object? b)
        {
            if (Compare(a, b, depth + 1) is not { } childHeight)
            {
                return false;
            }

            height = Math.Max(height, 1 + childHeight);
            return true;
        }
    }
}
