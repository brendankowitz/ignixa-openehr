// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>The JSON shape of a simplified-format document.</summary>
internal enum SdtShape
{
    /// <summary>One object of full field keys (Simplified Formats 4.3).</summary>
    Flat,

    /// <summary>Nested objects and arrays, one segment or suffix per property (Simplified Formats 4.4).</summary>
    Structured,
}
