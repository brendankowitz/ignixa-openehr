// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A constraint on a complex RM object and its attributes (AOM <c>C_COMPLEX_OBJECT</c>).</summary>
public class CComplexObject : CObject
{
    internal CComplexObject(string rmTypeName, string? nodeId, Interval<int> occurrences, IReadOnlyList<CAttribute> children)
        : base(rmTypeName, nodeId, occurrences, children)
    {
    }
}
