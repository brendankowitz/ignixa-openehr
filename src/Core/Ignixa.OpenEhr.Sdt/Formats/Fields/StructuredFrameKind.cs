// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>What a <see cref="StructuredFrame"/> holds, which decides how its members are read.</summary>
internal enum StructuredFrameKind
{
    /// <summary>The document object: one composition root and optionally <c>ctx</c>.</summary>
    Document,

    /// <summary>An occurrence object: path segments with arrays, and <c>|</c> suffix properties with primitives.</summary>
    Occurrence,

    /// <summary>The <c>ctx</c> object: context fields with primitives, arrays or suffix objects.</summary>
    Context,

    /// <summary>A multi-part context value: only <c>|</c> suffix properties with primitives.</summary>
    ContextParts,

    /// <summary>The array of a path segment: primitives (bare values) or occurrence objects.</summary>
    SegmentItems,

    /// <summary>The array of a repeated context field: primitives or multi-part objects.</summary>
    ContextItems,
}
