// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// An ELEMENT.null_flavour value, marked as such so <see cref="IDataTypeConverter.ToFhir"/> maps it to
/// data-absent-reason rather than through the generic DV_CODED_TEXT mapping.
/// </summary>
/// <remarks>
/// A null flavour is an ordinary DV_CODED_TEXT in the RM; only its position under ELEMENT gives it the
/// data-absent-reason meaning, so the caller states it. The wrapped value is held by reference and is not
/// validated here: a defining code outside the null_flavours set is reported by the conversion.
/// </remarks>
public sealed class NullFlavour
{
    public NullFlavour(DvCodedText value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
    }

    public DvCodedText Value { get; }
}
