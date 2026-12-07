// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Where a JSON node came from: its mapping key (null for sequence items and the root) and its value.</summary>
internal readonly record struct NodePosition(TextPosition? Key, TextPosition Value)
{
    /// <summary>Gets the position issues point at: the key when there is one, so a problem is shown on the line that names it.</summary>
    public TextPosition Anchor => Key ?? Value;
}
