// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>Which alternative of a merged coded-text-or-text value a field selects (Simplified Formats 4.7).</summary>
internal enum SdtValueBranch
{
    /// <summary>The field fits either alternative (shared text metadata), or the value is not merged.</summary>
    Either,

    /// <summary>A bare value, a code part, a display or a fragment: the coded text.</summary>
    Coded,

    /// <summary><c>|other</c>: free text.</summary>
    Text,
}
