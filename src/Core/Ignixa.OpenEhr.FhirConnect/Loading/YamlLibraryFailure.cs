// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>An input-driven failure that YamlDotNet raises as an ArgumentException instead of a YamlException.</summary>
internal enum YamlLibraryFailure
{
    /// <summary>A quoted-scalar escape names an invalid code point.</summary>
    InvalidEscape,

    /// <summary>A tag or %TAG directive does not form a valid tag.</summary>
    InvalidTag,
}
