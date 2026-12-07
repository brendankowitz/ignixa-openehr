// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// A range of the parsed text: <paramref name="Start"/> is a zero-based offset in UTF-16 code units into the
/// original input, and <paramref name="Length"/> counts code units. A zero length marks a position between
/// characters, such as the end of the input.
/// </summary>
public readonly record struct ArchetypePathSpan(int Start, int Length)
{
    /// <summary>The offset just past the span.</summary>
    public int End => Start + Length;

    public override string ToString() => $"{Start}..{End}";
}
