// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// One occurrence a field's key passes through: a retained web template node and its index, linked to the occurrence
/// above it. Identity of the occurrence is the chain of nodes and indices from the root.
/// </summary>
/// <param name="Parent">The occurrence above, or <see langword="null"/> below the root.</param>
/// <param name="Node">The retained node.</param>
/// <param name="Index">The occurrence index of a repeatable node.</param>
/// <param name="IndexSpan">Where the index is spelled, or where it would be; in the property of <paramref name="Ordinal"/>.</param>
/// <param name="Ordinal">The property visit the segment came from.</param>
internal sealed record SdtBoundOccurrence(SdtBoundOccurrence? Parent, WebTemplateNode Node, int? Index, SdtSpan IndexSpan, int Ordinal)
{
    /// <summary>Gets the occurrences from the one below the root down to this one.</summary>
    public SdtBoundOccurrence[] Chain()
    {
        int count = 0;
        for (SdtBoundOccurrence? current = this; current is not null; current = current.Parent)
        {
            count++;
        }

        var chain = new SdtBoundOccurrence[count];
        SdtBoundOccurrence? next = this;
        for (int position = count - 1; position >= 0; position--)
        {
            chain[position] = next!;
            next = next!.Parent;
        }

        return chain;
    }
}
