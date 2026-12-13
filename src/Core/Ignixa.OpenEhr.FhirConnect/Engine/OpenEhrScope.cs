// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The FHIR repetitions a write is made under: each frame says that the <c>n</c>-th match of a FHIR read drives the
/// openEHR occurrence a target addresses. Immutable; <see cref="Enter"/> returns a new, deeper scope.
/// </summary>
/// <remarks>
/// A frame creates distinct openEHR siblings only where its target's own template node repeats (design §2): the write
/// plan keys that node with the frame's ordinal. Frames whose node is a singleton, or that do not lie on a write's
/// route, leave the write's occurrences unchanged; repeated writes to a singleton then merge when equal and keep the
/// first value otherwise. Several frames driving one repeating node (a FHIR repetition nested in another, mapped to a
/// single openEHR repetition) key it by all their ordinals, outer first, so no two source occurrences alias.
/// </remarks>
internal sealed class OpenEhrScope
{
    private OpenEhrScope(OpenEhrScope? parent, OpenEhrTarget? driven, int ordinal)
    {
        Parent = parent;
        Driven = driven;
        Ordinal = ordinal;
    }

    /// <summary>The scope outside every FHIR repetition.</summary>
    public static OpenEhrScope Root { get; } = new(null, null, 0);

    private OpenEhrScope? Parent { get; }

    private OpenEhrTarget? Driven { get; }

    private int Ordinal { get; }

    /// <summary>Enters the <paramref name="ordinal"/>-th FHIR match driving the occurrence <paramref name="driven"/> addresses.</summary>
    /// <exception cref="ArgumentException"><paramref name="driven"/> is not an occurrence target.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ordinal"/> is negative.</exception>
    public OpenEhrScope Enter(OpenEhrTarget driven, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(driven);
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        if (driven.Kind != OpenEhrTargetKind.Occurrence)
        {
            throw new ArgumentException("Only an occurrence target can be driven by a FHIR repetition.", nameof(driven));
        }

        return new OpenEhrScope(this, driven, ordinal);
    }

    /// <summary>
    /// The ordinals of the frames that drive the repeating step <paramref name="index"/> of <paramref name="route"/>,
    /// outermost frame first: frames whose target ends at that step through the same template nodes.
    /// </summary>
    internal List<int> OrdinalsAt(IReadOnlyList<OpenEhrTargetStep> route, int index)
    {
        var ordinals = new List<int>();
        for (var frame = this; frame.Driven is { } driven; frame = frame.Parent!)
        {
            if (driven.Steps.Length == index + 1 && Prefixes(driven.Steps, route))
            {
                ordinals.Add(frame.Ordinal);
            }
        }

        ordinals.Reverse();
        return ordinals;
    }

    private static bool Prefixes(IReadOnlyList<OpenEhrTargetStep> prefix, IReadOnlyList<OpenEhrTargetStep> route)
    {
        for (var i = 0; i < prefix.Count; i++)
        {
            if (!prefix[i].SameNode(route[i]))
            {
                return false;
            }
        }

        return true;
    }
}
