// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>The JSON kind of an emitted <see cref="SdtValueToken"/>.</summary>
internal enum SdtValueTokenKind
{
    /// <summary>A JSON string.</summary>
    String,

    /// <summary>A JSON <c>true</c> or <c>false</c>.</summary>
    Boolean,

    /// <summary>A JSON integer token.</summary>
    Integer,

    /// <summary>A finite JSON number, written in its shortest round-tripping form.</summary>
    Real,

    /// <summary>A canonical RM object (<c>|raw</c>).</summary>
    Fragment,
}
