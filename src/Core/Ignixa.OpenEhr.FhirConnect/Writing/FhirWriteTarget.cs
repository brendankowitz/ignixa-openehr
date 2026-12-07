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
    internal FhirWriteTarget(FhirTargetWriter writer, WriteNode node, string path, FhirWriteOrigin origin)
    {
        Writer = writer;
        Node = node;
        Path = path;
        Origin = origin;
    }

    internal FhirTargetWriter Writer { get; }

    internal WriteNode Node { get; }

    /// <summary>Gets the FHIR path that reached the occurrence, from the resource root, as reported in issues.</summary>
    internal string Path { get; }

    /// <summary>Gets the origin of the call that produced this handle; later writes through it report with it.</summary>
    internal FhirWriteOrigin Origin { get; }

    /// <summary>Returns the FHIR path that reached the occurrence, for diagnostics.</summary>
    public override string ToString() => Path;
}
