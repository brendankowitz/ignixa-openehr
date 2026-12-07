// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A constraint on a <c>DV_QUANTITY</c> (openEHR profile <c>C_DV_QUANTITY</c>).</summary>
public sealed class CDvQuantity : CObject
{
    internal CDvQuantity(
        string rmTypeName,
        string? nodeId,
        Interval<int> occurrences,
        CodePhrase? property,
        IReadOnlyList<CQuantityItem> list,
        QuantityValue? assumedValue)
        : base(rmTypeName, nodeId, occurrences, [])
    {
        Property = property;
        List = list;
        AssumedValue = assumedValue;
    }

    /// <summary>Gets the measured property (openEHR terminology), or <see langword="null"/>.</summary>
    public CodePhrase? Property { get; }

    /// <summary>Gets the allowed units with their magnitude and precision, in document order; empty when unconstrained.</summary>
    public IReadOnlyList<CQuantityItem> List { get; }

    /// <summary>Gets the assumed value, or <see langword="null"/>.</summary>
    public QuantityValue? AssumedValue { get; }
}
