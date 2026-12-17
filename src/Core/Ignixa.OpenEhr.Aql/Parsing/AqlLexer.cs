// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// Pull-based AQL tokenizer. Never throws: malformed text yields a <see cref="TokenKind.Invalid"/> token. Tracks
/// 1-based line and column, treating CRLF, LF, and lone CR as one line break each.
/// </summary>
internal sealed class AqlLexer
{
    private const string MalformedUriMessage =
        "A MATCHES URI is absolute: a scheme, ':', then text without whitespace or '}', with each '%' starting two hex digits.";

    private readonly string _text;
    private int _offset;
    private int _line = 1;
    private int _column = 1;

    public AqlLexer(string text)
    {
        _text = text;
    }

    private AqlPosition Here => new AqlPosition(_line, _column);

    private char Current => _offset < _text.Length ? _text[_offset] : '\0';

    private char Next => _offset + 1 < _text.Length ? _text[_offset + 1] : '\0';

    public Token NextToken()
    {
        SkipTrivia();
        AqlPosition start = Here;
        if (_offset >= _text.Length)
        {
            return new Token(TokenKind.End, string.Empty, start);
        }

        char c = Current;
        if (AqlSyntax.IsIdentifierStart(c))
        {
            return new Token(TokenKind.Identifier, ReadWhile(AqlSyntax.IsIdentifierPart), start);
        }

        if (char.IsAsciiDigit(c))
        {
            return ReadNumber(start);
        }

        return c switch
        {
            '\'' or '"' => ReadString(start),
            '$' => ReadParameter(start),
            '/' => Single(TokenKind.Slash, start),
            '[' => Single(TokenKind.LeftBracket, start),
            ']' => Single(TokenKind.RightBracket, start),
            '(' => Single(TokenKind.LeftParen, start),
            ')' => Single(TokenKind.RightParen, start),
            '{' => Single(TokenKind.LeftBrace, start),
            '}' => Single(TokenKind.RightBrace, start),
            ',' => Single(TokenKind.Comma, start),
            '*' => Single(TokenKind.Star, start),
            '-' => Single(TokenKind.Minus, start),
            '=' => Single(TokenKind.Equal, start),
            '<' => Next == '=' ? Double(TokenKind.LessOrEqual, start) : Single(TokenKind.Less, start),
            '>' => Next == '=' ? Double(TokenKind.GreaterOrEqual, start) : Single(TokenKind.Greater, start),
            '!' when Next == '=' => Double(TokenKind.NotEqual, start),
            _ => ReadInvalidCharacter(start),
        };
    }

    /// <summary>
    /// Reads the first token inside a predicate. A node id such as <c>openEHR-EHR-OBSERVATION.bp.v1</c> or
    /// <c>id3.1</c> contains '.' and '-', which are not identifier characters elsewhere, so it is read as one
    /// <see cref="TokenKind.NodeId"/>. A plain identifier, or anything not starting with a letter, lexes normally.
    /// </summary>
    public Token NextPredicateHeadToken()
    {
        SkipTrivia();
        if (!char.IsAsciiLetter(Current))
        {
            return NextToken();
        }

        AqlPosition start = Here;
        string text = ReadWhile(c => AqlSyntax.IsIdentifierPart(c) || c == '.' || (c == '-' && Next != '-'));
        return new Token(AqlSyntax.IsIdentifier(text) ? TokenKind.Identifier : TokenKind.NodeId, text, start);
    }

    /// <summary>
    /// Reads the single URI of <c>MATCHES {uri}</c> if one starts here. A URI is not a token anywhere else: its ':' and
    /// '/' would otherwise lex as an invalid character and a path separator. The text up to whitespace or '}' is a valid
    /// URI, which returns a <see cref="TokenKind.Uri"/> token for that whole span. Otherwise, if the raw run before the
    /// first whitespace, '}', ',', quote, parenthesis, or "--" (a line comment) holds ':' or '/', the text was meant as a
    /// URI and is malformed (relative, a bad scheme, or a bad percent escape): the result is a
    /// <see cref="TokenKind.Invalid"/> token with a
    /// fixed message that does not repeat the text. No other MATCHES item has a raw run with ':' or '/', so anything else
    /// consumes nothing beyond trivia and returns <see langword="null"/>, and the caller lexes the value normally.
    /// </summary>
    public Token? TryReadUri()
    {
        SkipTrivia();
        (int offset, int line, int column) = (_offset, _line, _column);
        AqlPosition start = Here;
        ReadWhile(c => !char.IsWhiteSpace(c) && c != '}');
        string span = _text[offset.._offset];
        if (AqlSyntax.IsMatchesUri(span))
        {
            return new Token(TokenKind.Uri, span, start);
        }

        int runEnd = RunEnd(span);
        if (span.AsSpan(0, runEnd).IndexOfAny(':', '/') >= 0)
        {
            return new Token(TokenKind.Invalid, MalformedUriMessage, start);
        }

        (_offset, _line, _column) = (offset, line, column);
        return null;
    }

    // A raw run ends at ',', a quote, a parenthesis, or "--", which starts a line comment after a number or parameter.
    private static int RunEnd(string span)
    {
        int end = span.AsSpan().IndexOfAny(",'\"()");
        int comment = span.IndexOf("--", StringComparison.Ordinal);
        return (end, comment) switch
        {
            (< 0, < 0) => span.Length,
            (< 0, _) => comment,
            (_, < 0) => end,
            _ => Math.Min(end, comment),
        };
    }

    private void SkipTrivia()
    {
        while (_offset < _text.Length)
        {
            if (char.IsWhiteSpace(Current))
            {
                Advance();
            }
            else if (Current == '-' && Next == '-')
            {
                while (_offset < _text.Length && Current is not ('\n' or '\r'))
                {
                    Advance();
                }
            }
            else
            {
                return;
            }
        }
    }

    private void Advance()
    {
        char c = _text[_offset++];
        if (c == '\n' || (c == '\r' && Current != '\n'))
        {
            _line++;
            _column = 1;
        }
        else if (c != '\r')
        {
            _column++;
        }
    }

    private string ReadWhile(Func<char, bool> predicate)
    {
        int start = _offset;
        while (_offset < _text.Length && predicate(Current))
        {
            Advance();
        }

        return _text[start.._offset];
    }

    private Token Single(TokenKind kind, AqlPosition start)
    {
        string text = _text.Substring(_offset, 1);
        Advance();
        return new Token(kind, text, start);
    }

    private Token Double(TokenKind kind, AqlPosition start)
    {
        string text = _text.Substring(_offset, 2);
        Advance();
        Advance();
        return new Token(kind, text, start);
    }

    private Token ReadNumber(AqlPosition start)
    {
        int begin = _offset;
        ReadWhile(char.IsAsciiDigit);
        if (Current == '.' && char.IsAsciiDigit(Next))
        {
            Advance();
            ReadWhile(char.IsAsciiDigit);
        }

        // An exponent stays in the Number token so the parser can report the whole literal as unsupported; 'e' or
        // 'E' with no digits after its optional sign is not an exponent and lexes as the following identifier.
        if (Current is 'e' or 'E')
        {
            int digit = _offset + (Next is '+' or '-' ? 2 : 1);
            if (digit < _text.Length && char.IsAsciiDigit(_text[digit]))
            {
                while (_offset < digit)
                {
                    Advance();
                }

                ReadWhile(char.IsAsciiDigit);
            }
        }

        return new Token(TokenKind.Number, _text[begin.._offset], start);
    }

    /// <summary>
    /// Reads a quoted string on one line. <c>\'</c>, <c>\"</c>, and <c>\\</c> are unescaped; any other backslash
    /// sequence is kept verbatim so LIKE escapes such as <c>\*</c> reach the pattern intact.
    /// </summary>
    private Token ReadString(AqlPosition start)
    {
        char quote = Current;
        Advance();
        StringBuilder value = new StringBuilder();
        while (_offset < _text.Length && Current is not ('\n' or '\r'))
        {
            char c = Current;
            if (c == quote)
            {
                Advance();
                return new Token(TokenKind.String, value.ToString(), start);
            }

            if (c == '\\' && Next is '\'' or '"' or '\\')
            {
                Advance();
                c = Current;
            }

            value.Append(c);
            Advance();
        }

        return new Token(TokenKind.Invalid, "Unterminated string; strings end on the line they start.", start);
    }

    private Token ReadParameter(AqlPosition start)
    {
        Advance();
        string name = ReadWhile(AqlSyntax.IsIdentifierPart);
        return name.Length == 0
            ? new Token(TokenKind.Invalid, "Expected a parameter name after '$'.", start)
            : new Token(TokenKind.Parameter, name, start);
    }

    private Token ReadInvalidCharacter(AqlPosition start)
    {
        char c = Current;
        Advance();
        string shown = char.IsControl(c) || char.IsSurrogate(c) ? $"U+{(int)c:X4}" : $"'{c}'";
        return new Token(TokenKind.Invalid, $"Unexpected character {shown}.", start);
    }
}
