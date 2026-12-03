// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A reference to an external constraint by ac-code (AOM <c>CONSTRAINT_REF</c>).</summary>
public sealed class ConstraintRef : CObject
{
    internal ConstraintRef(string rmTypeName, string? nodeId, Interval<int> occurrences, string reference)
        : base(rmTypeName, nodeId, occurrences, [])
    {
        Reference = reference;
    }

    /// <summary>Gets the referenced ac-code.</summary>
    public string Reference { get; }
}
