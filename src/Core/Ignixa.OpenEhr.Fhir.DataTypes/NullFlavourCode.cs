// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>The openEHR <c>null_flavours</c> codes (terminology <c>openehr</c>); the value is the code.</summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Members are openEHR terminology codes; 0 is not a code and is rejected by ConversionOptions.")]
public enum NullFlavourCode
{
    Unknown = 253,
    NoInformation = 271,
    Masked = 272,
    NotApplicable = 273,
}
