// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Parsing;

internal enum TokenKind
{
    End,
    Invalid,
    Identifier,

    /// <summary>A predicate head containing '.' or '-', such as an archetype id or <c>id3.1</c>.</summary>
    NodeId,
    Number,
    String,
    Parameter,
    Slash,
    LeftBracket,
    RightBracket,
    LeftParen,
    RightParen,
    LeftBrace,
    RightBrace,
    Comma,
    Star,
    Minus,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,

    /// <summary>A terminology URI in MATCHES braces, read only on request; see <see cref="AqlLexer.TryReadUri"/>, which reports a malformed one as <see cref="Invalid"/>.</summary>
    Uri,
}
