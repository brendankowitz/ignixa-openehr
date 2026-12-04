// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// An immutable, positioned openEHR archetype path (ADR 2612, contract C-PATH@1), such as
/// <c>/content[openEHR-EHR-OBSERVATION.blood_pressure.v1]/data[at0001]/events[at0006][2]</c>.
/// </summary>
/// <remarks>
/// <para>
/// A path is <c>/</c> (the root), or segments separated by <c>/</c>; a leading <c>/</c> makes it absolute.
/// A segment is the parent step <c>..</c> or an RM attribute name with bracketed predicates: a node id
/// (at-code, id-code or archetype id, optionally namespaced as <c>org.openehr::openEHR-EHR-...</c>),
/// <c>name/value='...'</c> (or the <c>[at0001,'...']</c> shorthand), and a one-based position <c>[n]</c>.
/// Terms in one bracket combine with <c>and</c>. A segment has at most one predicate of each kind, and a
/// position is last and alone in its brackets.
/// </para>
/// <para>
/// Every <see cref="ArchetypePathSpan"/> is a zero-based offset, in UTF-16 code units, into <see cref="Text"/>.
/// </para>
/// </remarks>
public sealed class ArchetypePath
{
    /// <summary>The longest input, in UTF-16 code units, that <see cref="Parse(string)"/> accepts.</summary>
    public const int MaxLength = 4096;

    internal ArchetypePath(string text, bool isAbsolute, ImmutableArray<ArchetypePathSegment> segments)
    {
        Text = text;
        IsAbsolute = isAbsolute;
        Segments = segments;
    }

    /// <summary>The original input; every <see cref="ArchetypePathSpan"/> in the path is an offset into it.</summary>
    public string Text { get; }

    /// <summary>Whether the path starts with <c>/</c> and so is resolved from the original root.</summary>
    public bool IsAbsolute { get; }

    /// <summary>Whether the path is exactly <c>/</c>.</summary>
    public bool IsRoot => IsAbsolute && Segments.IsEmpty;

    public ImmutableArray<ArchetypePathSegment> Segments { get; }

    /// <summary>
    /// Parses <paramref name="text"/>. Invalid content never throws: it yields a result with one positioned issue.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static ArchetypePathParseResult Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return ArchetypePathParser.Parse(text);
    }

    /// <summary>Parses <paramref name="text"/>, returning <see langword="false"/> instead of issues.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static bool TryParse(string text, [NotNullWhen(true)] out ArchetypePath? path)
    {
        path = Parse(text).Path;
        return path is not null;
    }

    public override string ToString() => Text;
}
