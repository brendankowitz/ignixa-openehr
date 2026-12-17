// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The kind of value a <see cref="WebTemplateScalar"/> holds, which decides how it is written to JSON.</summary>
public enum WebTemplateScalarKind
{
    /// <summary>A whole number, written as a JSON integer.</summary>
    WholeNumber,

    /// <summary>A real number, written as a JSON number that always has a fractional part.</summary>
    RealNumber,

    /// <summary>Text, such as a date, time or duration bound, written as a JSON string.</summary>
    Text,

    /// <summary>A boolean, written as <c>true</c> or <c>false</c>.</summary>
    Boolean,
}
