// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The FHIR source occurrence a write is made in: a chain of frames, each saying that one match of one FHIR read drives
/// the openEHR occurrence a target addresses. Immutable; <see cref="Enter"/> returns a new, deeper scope.
/// </summary>
/// <remarks>
/// <para>
/// A frame's identity is its read, its ordinal in that read and the identity of the frame it was entered in, so two
/// frames are the same source occurrence exactly when they were entered by the same reads at the same ordinals all the
/// way from the root. Mappings that write in the same source occurrence share their openEHR occurrences.
/// </para>
/// <para>
/// For each template node on a write's route, the <em>owner</em> is the innermost frame whose target is that node or
/// one of its ancestors (the root scope when there is none). A repeating node is keyed by its owner's identity, so
/// distinct source occurrences never alias, also when they differ only above a singleton. A singleton belongs to the
/// first owner that fills it: a later owner of the same lineage (an ancestor or a descendant frame) shares it, and a
/// competing one is refused unless every value it writes is already there.
/// </para>
/// </remarks>
internal sealed class OpenEhrScope
{
    private OpenEhrScope(OpenEhrScope? parent, OpenEhrTarget? driven, int ordinal, string identity)
    {
        Parent = parent;
        Driven = driven;
        Ordinal = ordinal;
        Identity = identity;
        Depth = parent is null ? 0 : parent.Depth + 1;
    }

    /// <summary>The scope outside every FHIR repetition.</summary>
    public static OpenEhrScope Root { get; } = new(null, null, 0, string.Empty);

    /// <summary>The number of frames from the root.</summary>
    internal int Depth { get; }

    /// <summary>
    /// The frame chain from the root, self-delimiting: one identity starts with another exactly when that frame is an
    /// ancestor (or the same frame). Never shown in an issue or passed anywhere but to the builder's occurrence keys.
    /// </summary>
    internal string Identity { get; }

    private OpenEhrScope? Parent { get; }

    private OpenEhrTarget? Driven { get; }

    private int Ordinal { get; }

    /// <summary>Enters match <paramref name="ordinal"/> of the read <paramref name="read"/>, which drives the occurrence <paramref name="driven"/> addresses.</summary>
    /// <param name="driven">The occurrence target the read repeats.</param>
    /// <param name="read">
    /// A stable identity of the FHIR read within the enclosing frame, such as the mapping's position and FHIR path: two
    /// reads with different identities never share an occurrence. It is compared ordinally and is never shown.
    /// </param>
    /// <param name="ordinal">The match's position in the read; it orders repeats in source order.</param>
    /// <exception cref="ArgumentException"><paramref name="driven"/> is not an occurrence target.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ordinal"/> is negative.</exception>
    public OpenEhrScope Enter(OpenEhrTarget driven, string read, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(driven);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        if (driven.Kind != OpenEhrTargetKind.Occurrence)
        {
            throw new ArgumentException("Only an occurrence target can be driven by a FHIR repetition.", nameof(driven));
        }

        return new OpenEhrScope(this, driven, ordinal, string.Create(CultureInfo.InvariantCulture, $"{Identity}{read.Length}:{read}#{ordinal};"));
    }

    /// <summary>The owner of step <paramref name="index"/> of <paramref name="route"/>: the innermost frame driving it or an ancestor of it.</summary>
    internal OpenEhrScope Owner(IReadOnlyList<OpenEhrTargetStep> route, int index)
    {
        for (var frame = this; frame.Driven is { } driven; frame = frame.Parent!)
        {
            if (driven.Steps.Length <= index + 1 && Prefixes(driven.Steps, route))
            {
                return frame;
            }
        }

        return Root;
    }

    /// <summary>
    /// The owner of an RM singleton directly below the composition that the template does not declare (its context):
    /// the innermost frame driving the composition itself, or the root scope.
    /// </summary>
    internal OpenEhrScope OwnerOfRoot()
    {
        for (var frame = this; frame.Driven is { } driven; frame = frame.Parent!)
        {
            if (driven.Steps.Length == 0)
            {
                return frame;
            }
        }

        return Root;
    }

    /// <summary>
    /// Whether a frame of this scope already drives the node <paramref name="route"/> addresses or a node below it, so a
    /// FHIR repetition that addresses it again re-enters an existing occurrence rather than driving a new one.
    /// </summary>
    internal bool Covers(IReadOnlyList<OpenEhrTargetStep> route)
    {
        for (var frame = this; frame.Driven is { } driven; frame = frame.Parent!)
        {
            if (driven.Steps.Length >= route.Count && Prefixes(route, driven.Steps))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The ordinals of this frame chain, outermost first; repeats of one node are ordered by them.</summary>
    internal IReadOnlyList<int> Ordinals()
    {
        var ordinals = new List<int>();
        for (var frame = this; frame.Driven is not null; frame = frame.Parent!)
        {
            ordinals.Add(frame.Ordinal);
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
