// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// Tokens of an archetype path. <see cref="ArchetypePathTokenizer"/> reads the first four outside brackets and the
/// next five inside them; the last three are malformed text, after which it stops.
/// </summary>
internal enum ArchetypePathTokenKind
{
    /// <summary><c>/</c> between segments.</summary>
    Slash,

    /// <summary>An RM attribute name: <c>(ALPHA | "_") *(ALPHA | DIGIT | "_")</c>.</summary>
    Name,

    /// <summary><c>..</c> followed by the end, <c>/</c> or <c>[</c>.</summary>
    Parent,

    /// <summary><c>[</c> opening a predicate group.</summary>
    LeftBracket,

    /// <summary><c>]</c> closing a predicate group.</summary>
    RightBracket,

    /// <summary><c>,</c> before a node id's shorthand name.</summary>
    Comma,

    /// <summary>A run of word characters: a node id, <c>name/value</c>, a position, <c>and</c>, or an unsupported word.</summary>
    Word,

    /// <summary>A run of comparison characters (<c>= ! &lt; &gt;</c>).</summary>
    Operator,

    /// <summary>A well-formed quoted string, quotes included.</summary>
    Quoted,

    /// <summary>One code unit that starts no token in its context.</summary>
    Unexpected,

    /// <summary>A quoted string up to and including an escape other than <c>\'</c>, <c>\"</c> or <c>\\</c>.</summary>
    BadEscape,

    /// <summary>A quoted string that reaches the end of the text, quote first.</summary>
    Unterminated,
}
