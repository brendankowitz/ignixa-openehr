// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The primitive type of a web template input.</summary>
public enum WebTemplateInputType
{
    /// <summary>Free text (<c>TEXT</c>).</summary>
    Text,

    /// <summary>A code from a list (<c>CODED_TEXT</c>).</summary>
    CodedText,

    /// <summary>A real number (<c>DECIMAL</c>).</summary>
    RealNumber,

    /// <summary>A whole number (<c>INTEGER</c>).</summary>
    WholeNumber,

    /// <summary>A boolean (<c>BOOLEAN</c>).</summary>
    Boolean,

    /// <summary>A date (<c>DATE</c>).</summary>
    Date,

    /// <summary>A time (<c>TIME</c>).</summary>
    Time,

    /// <summary>A date and time (<c>DATETIME</c>).</summary>
    DateTime,
}
