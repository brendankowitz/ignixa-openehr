// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// One condition of a path segment: <see cref="NodeIdPredicate"/>, <see cref="NameValuePredicate"/> or
/// <see cref="PositionPredicate"/>. Instances are created only by the parser, so their values are always valid.
/// </summary>
public abstract class ArchetypePathPredicate
{
    private protected ArchetypePathPredicate(ArchetypePathSpan span)
    {
        Span = span;
    }

    /// <summary>The predicate's text in the original input, excluding brackets and separators.</summary>
    public ArchetypePathSpan Span { get; }
}
