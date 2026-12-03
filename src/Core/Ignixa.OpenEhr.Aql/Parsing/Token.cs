// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// A lexed token. <see cref="Text"/> is the identifier or number text, the unescaped string value, the parameter
/// name without <c>$</c>, or the error message for <see cref="TokenKind.Invalid"/>.
/// </summary>
internal readonly record struct Token(TokenKind Kind, string Text, AqlPosition Position)
{
    public bool IsKeyword(string keyword) =>
        Kind == TokenKind.Identifier && Text.Equals(keyword, StringComparison.OrdinalIgnoreCase);

    public string Describe() => Kind switch
    {
        TokenKind.End => "end of query",
        TokenKind.String => "a string",
        TokenKind.Parameter => $"'${Text}'",
        _ => $"'{Text}'",
    };
}
