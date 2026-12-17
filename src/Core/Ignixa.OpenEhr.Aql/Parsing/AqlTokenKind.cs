// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// Kinds of token produced by <see cref="AqlTokenizer"/>. The end of the query is the end of the token list, not a
/// token. The four kinds from <see cref="UnexpectedCharacter"/> on are malformed text: the tokenizer stops after the
/// first one, and the grammar reports it when it becomes the current token.
/// </summary>
internal enum AqlTokenKind
{
    /// <summary>
    /// Never produced: the kind of the empty token that lookahead returns past the last token, so a kind test on it
    /// never matches a real kind.
    /// </summary>
    End,

    /// <summary>An identifier or keyword, <c>[A-Za-z_][A-Za-z0-9_]*</c>; keywords are matched case-insensitively.</summary>
    Identifier,

    /// <summary>A node id holding '.' or '-', such as <c>id3.1</c>; lexed only as the first token of a predicate.</summary>
    NodeId,

    /// <summary>An unsigned number, <c>digits[.digits][(e|E)[+|-]digits]</c>; an exponent is reported by the grammar.</summary>
    Number,

    /// <summary>A quoted string on one line, quotes included in the span.</summary>
    String,

    /// <summary>A parameter, <c>$name</c>, '$' included in the span.</summary>
    Parameter,

    /// <summary>The absolute URI of <c>MATCHES {uri}</c>; lexed only as the first item after <c>MATCHES {</c>.</summary>
    Uri,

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

    /// <summary>A character that starts no token; its span is that one UTF-16 code unit.</summary>
    UnexpectedCharacter,

    /// <summary>A string with no closing quote on its line; its span runs from the quote to the line end.</summary>
    UnterminatedString,

    /// <summary>A '$' with no parameter name after it.</summary>
    MissingParameterName,

    /// <summary>A <c>MATCHES {...}</c> item meant as a URI (it holds ':' or '/') that is not an absolute URI.</summary>
    MalformedUri,
}
