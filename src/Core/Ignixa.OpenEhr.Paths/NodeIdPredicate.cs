// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// Matches a node whose <c>archetype_node_id</c> equals <see cref="Value"/> ordinally: an at-code or id-code
/// (<c>at0001</c>, specialised <c>at0001.1</c>, <c>id5</c>) or an archetype id, optionally namespaced
/// (<c>org.openehr::openEHR-EHR-OBSERVATION.blood_pressure.v1</c>). A namespace is part of the value and is
/// never stripped.
/// </summary>
public sealed class NodeIdPredicate : ArchetypePathPredicate
{
    internal NodeIdPredicate(string value, ArchetypePathSpan span)
        : base(span)
    {
        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;
}
