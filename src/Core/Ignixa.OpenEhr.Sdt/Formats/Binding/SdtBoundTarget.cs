// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>Which object of its last occurrence a bound field assigns.</summary>
internal enum SdtBoundTarget
{
    /// <summary>The occurrence's own object: a structure's attribute or fragment, or a node that is itself a value.</summary>
    Occurrence,

    /// <summary>The value of an element-value node, under the element.</summary>
    Value,

    /// <summary>The hidden history of an observation (<c>history_origin</c>).</summary>
    History,
}
