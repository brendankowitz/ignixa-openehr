// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>Which production a STRUCTURED property name is parsed with.</summary>
internal enum StructuredPropertyRole
{
    /// <summary>A composition root: an <c>id</c> without index.</summary>
    Root,

    /// <summary>A path segment (<c>id</c> or <c>_word</c>, optional index) or, when it starts with <c>|</c>, a tail of suffixes.</summary>
    Segment,

    /// <summary>A context field under <c>ctx</c>: a <c>word</c> with an optional index.</summary>
    ContextField,
}
