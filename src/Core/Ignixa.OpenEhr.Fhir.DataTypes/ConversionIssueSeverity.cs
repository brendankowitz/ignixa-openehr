// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>The severity of a <see cref="ConversionIssue"/>.</summary>
public enum ConversionIssueSeverity
{
    /// <summary>The conversion produced no value because of this issue.</summary>
    Fatal,

    /// <summary>A value was produced, but the information at the issue's path was not carried.</summary>
    Warning,
}
