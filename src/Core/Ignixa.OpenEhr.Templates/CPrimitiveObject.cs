// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A constraint on a primitive RM value (AOM <c>C_PRIMITIVE_OBJECT</c>).</summary>
public sealed class CPrimitiveObject : CObject
{
    internal CPrimitiveObject(string rmTypeName, string? nodeId, Interval<int> occurrences, CPrimitive item)
        : base(rmTypeName, nodeId, occurrences, [])
    {
        Item = item;
    }

    /// <summary>Gets the primitive constraint, such as <see cref="CString"/> or <see cref="CInteger"/>.</summary>
    public CPrimitive Item { get; }
}
