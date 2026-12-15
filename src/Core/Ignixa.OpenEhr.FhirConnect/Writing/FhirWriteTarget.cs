// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// An opaque handle to one occurrence of a resource being written by a <see cref="FhirTargetWriter"/>: the resource
/// root, an occurrence of a backbone or complex element, or a primitive slot. Handles of the same occurrence share it,
/// so writes through them land in one element.
/// </summary>
public sealed class FhirWriteTarget
{
    private readonly WriteNode _node;

    internal FhirWriteTarget(FhirTargetWriter writer, WriteNode node, string path, FhirWriteOrigin origin, bool selectsSecurity = false)
    {
        Writer = writer;
        _node = node;
        Path = path;
        Origin = origin;
        SelectsSecurity = selectsSecurity;
    }

    internal FhirTargetWriter Writer { get; }

    /// <summary>Gets the occurrence addressed, following a binding made by a merge (see <see cref="WriteNode.Resolved"/>).</summary>
    internal WriteNode Node => _node.Resolved;

    /// <summary>
    /// Gets whether the handle was resolved through a <c>where(security...)</c> selector on the resource's Meta. The
    /// selector may have found an occurrence that is already populated, which then records no selector of its own; a
    /// write through the handle still intends the label.
    /// </summary>
    internal bool SelectsSecurity { get; }

    /// <summary>Gets the FHIR path that reached the occurrence, from the resource root, as reported in issues.</summary>
    internal string Path { get; }

    /// <summary>Gets the origin of the call that produced this handle; later writes through it report with it.</summary>
    internal FhirWriteOrigin Origin { get; }

    /// <summary>Returns the FHIR path that reached the occurrence, for diagnostics.</summary>
    public override string ToString() => Path;
}
