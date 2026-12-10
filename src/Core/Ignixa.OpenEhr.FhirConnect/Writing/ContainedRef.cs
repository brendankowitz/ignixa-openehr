// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// A contained resource of the top-level resource a <see cref="FhirTargetWriter"/> writes. Write its content through
/// <see cref="Root"/> and point references at it with <see cref="FhirTargetWriter.SetReference"/>; its local id is
/// assigned in populated-reference order and never reused within its top-level owner.
/// </summary>
public sealed class ContainedRef
{
    internal ContainedRef(FhirTargetWriter writer, WriteNode node, FhirWriteTarget root, int index)
    {
        Writer = writer;
        Node = node;
        Root = root;
        Index = index;
    }

    /// <summary>Gets the contained resource's type.</summary>
    public string ResourceType => Node.Type!;

    /// <summary>Gets the handle of the contained resource's root.</summary>
    public FhirWriteTarget Root { get; }

    internal FhirTargetWriter Writer { get; }

    internal WriteNode Node { get; }

    /// <summary>Gets the creation index, which identifies the reference before ids are assigned.</summary>
    internal int Index { get; }
}
