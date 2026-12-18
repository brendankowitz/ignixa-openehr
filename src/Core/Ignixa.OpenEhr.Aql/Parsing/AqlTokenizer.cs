// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Superpower;
using Superpower.Model;

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// Superpower tokenizer for AQL. It never fails: malformed text becomes one of the invalid <see cref="AqlTokenKind"/>s
/// and tokenizing stops there, since the grammar cannot read past it. Each token's <see cref="Position"/> carries the
/// AQL line and column (1-based; CRLF, LF, and a lone CR are one line break each), which differ from Superpower's own
/// counting for a lone CR.
/// <para>
/// Three spots lex by context, decided from the tokens already produced:
/// the first token of a predicate (after '[', or after <c>[archetype_node_id =</c> or <c>and archetype_node_id =</c>
/// inside one) reads a node id such as <c>openEHR-EHR-OBSERVATION.bp.v1</c> whole; and the item after
/// <c>MATCHES {</c> may be a URI. Ordinary identifiers cannot contain '.', ':', or '-'.
/// </para>
/// One instance tokenizes one text at a time; it is not thread-safe.
/// </summary>
internal sealed class AqlTokenizer : Tokenizer<AqlTokenKind>
{
    private string _text = string.Empty;
    private int _offset;
    private int _line;
    private int _column;
    private int _bracketDepth;
    private int _braceDepth;
    private (AqlTokenKind Kind, int Begin, int Length)? _previous;
    private (AqlTokenKind Kind, int Begin, int Length)? _beforePrevious;
    private (AqlTokenKind Kind, int Begin, int Length)? _thirdPrevious;

    private char Current => _offset < _text.Length ? _text[_offset] : '\0';

    private char Next => _offset + 1 < _text.Length ? _text[_offset + 1] : '\0';

    private Position Here => new Position(_offset, _line, _column);

    /// <summary>True for the kinds that are malformed text rather than a token.</summary>
    public static bool IsInvalid(AqlTokenKind kind) => kind >= AqlTokenKind.UnexpectedCharacter;

    /// <summary>The fixed issue message for an invalid token.</summary>
    public static string InvalidMessage(Token<AqlTokenKind> token) => token.Kind switch
    {
        AqlTokenKind.UnexpectedCharacter => DescribeCharacter(token.Span.ConsumeChar().Value),
        AqlTokenKind.UnterminatedString => "Unterminated string; strings end on the line they start.",
        AqlTokenKind.MissingParameterName => "Expected a parameter name after '$'.",
        AqlTokenKind.MalformedUri =>
            "A MATCHES URI is absolute: a scheme, ':', then text without whitespace or '}', with each '%' starting two hex digits.",
        _ => throw new ArgumentOutOfRangeException(nameof(token), token.Kind, "The token is not invalid."),
    };

    private static string DescribeCharacter(char c) =>
        char.IsControl(c) || char.IsSurrogate(c) ? $"Unexpected character U+{(int)c:X4}." : $"Unexpected character '{c}'.";

    /// <summary>Position after tokenization, including trailing trivia that is absent from the token list.</summary>
    public AqlPosition EndPosition => new(_line, _column);

    protected override IEnumerable<Result<AqlTokenKind>> Tokenize(TextSpan span)
    {
        _text = span.Source!;
        (_offset, _line, _column, _bracketDepth, _braceDepth) = (0, 1, 1, 0, 0);
        (_previous, _beforePrevious, _thirdPrevious) = (null, null, null);
        while (true)
        {
            SkipTrivia();
            if (_offset >= _text.Length)
            {
                yield break;
            }

            Position start = Here;
            AqlTokenKind kind = (IsUriContext() ? ReadUri() : null)
                ?? (IsPredicateHeadContext() ? ReadPredicateHead() : ReadToken());
            yield return Result.Value(kind, SpanFrom(start), SpanFrom(Here));

            _bracketDepth += kind switch
            {
                AqlTokenKind.LeftBracket => 1,
                AqlTokenKind.RightBracket => -1,
                _ => 0,
            };
            _braceDepth += kind switch
            {
                AqlTokenKind.LeftBrace => 1,
                AqlTokenKind.RightBrace => -1,
                _ => 0,
            };
            (_thirdPrevious, _beforePrevious, _previous) = (_beforePrevious, _previous, (kind, start.Absolute, _offset - start.Absolute));
            if (IsInvalid(kind))
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// True when <paramref name="prefix"/> is a whole literal or parameter (<c>$name</c>, TRUE, FALSE, NULL, or a
    /// number). Only after a complete value does "--" in a MATCHES item start a line comment; anywhere else it is
    /// text, so a URI with "--" is not split. A complete scientific token wins even if its value is out of range:
    /// the grammar reports the numeric issue at that token.
    /// </summary>
    private static bool IsCompleteValue(ReadOnlySpan<char> prefix)
    {
        if (prefix.StartsWith('$'))
        {
            foreach (char c in prefix[1..])
            {
                if (!AqlSyntax.IsIdentifierPart(c))
                {
                    return false;
                }
            }

            return prefix.Length > 1;
        }

        if (prefix.Equals("TRUE", StringComparison.OrdinalIgnoreCase)
            || prefix.Equals("FALSE", StringComparison.OrdinalIgnoreCase)
            || prefix.Equals("NULL", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        ReadOnlySpan<char> digits = prefix.StartsWith('-') ? prefix[1..] : prefix;
        return !digits.IsEmpty && NumberLength(digits) == digits.Length
            && (AqlNumberLiteral.HasExponent(digits)
                || AqlNumberLiteral.Create(prefix.ToString(), AqlPosition.None).Literal is not null);
    }

    // Lists cannot nest. Avoid rescanning the same suffix for every '{' in repeated malformed MATCHES runs.
    private bool IsUriContext() =>
        _braceDepth == 1 && _previous?.Kind == AqlTokenKind.LeftBrace
        && IsIdentifier(_beforePrevious, "MATCHES", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The first token of a predicate follows '['; the value of the standard node id form <c>archetype_node_id =</c>,
    /// at the head of a predicate or after its <c>and</c>, is one too.
    /// </summary>
    private bool IsPredicateHeadContext() =>
        _previous?.Kind == AqlTokenKind.LeftBracket
        || (_previous?.Kind == AqlTokenKind.Equal
            && _bracketDepth > 0
            && IsIdentifier(_beforePrevious, "archetype_node_id", StringComparison.Ordinal)
            && (_thirdPrevious?.Kind == AqlTokenKind.LeftBracket || IsIdentifier(_thirdPrevious, "AND", StringComparison.OrdinalIgnoreCase)));

    private bool IsIdentifier((AqlTokenKind Kind, int Begin, int Length)? token, string text, StringComparison comparison) =>
        token is { Kind: AqlTokenKind.Identifier } t && _text.AsSpan(t.Begin, t.Length).Equals(text, comparison);

    private TextSpan SpanFrom(Position position) => new TextSpan(_text, position, _text.Length - position.Absolute);

    /// <summary>
    /// Reads the URI of <c>MATCHES {uri}</c>: the text up to whitespace or '}'. When that is not an absolute URI but
    /// its raw run (up to ',', a quote, a parenthesis, or a "--" comment after a complete value) holds ':' or '/', it
    /// was meant as one and is malformed. Otherwise nothing is consumed and the item lexes normally.
    /// </summary>
    private AqlTokenKind? ReadUri()
    {
        int end = _offset;
        while (end < _text.Length && !char.IsWhiteSpace(_text[end]) && _text[end] != '}')
        {
            end++;
        }

        ReadOnlySpan<char> span = _text.AsSpan(_offset, end - _offset);

        // TRUE--note:x is also a syntactically valid URI. A complete value wins before trying the scheme.
        int comment = span.IndexOf("--", StringComparison.Ordinal);
        if (comment >= 0 && IsCompleteValue(span[..comment]))
        {
            return null;
        }

        int delimiter = span.IndexOfAny(",'\"()");
        AqlTokenKind kind;
        if (AqlSyntax.IsMatchesUri(span.ToString()))
        {
            kind = AqlTokenKind.Uri;
        }
        else if (span[..(delimiter < 0 ? span.Length : delimiter)].IndexOfAny(':', '/') >= 0)
        {
            kind = AqlTokenKind.MalformedUri;
        }
        else
        {
            return null;
        }

        while (_offset < end)
        {
            Advance();
        }

        return kind;
    }

    /// <summary>
    /// Reads a predicate head: a word starting with a letter and holding identifier characters, '.', and '-' not
    /// followed by '-'. It is an identifier when it is one, otherwise a node id. Anything else lexes normally.
    /// </summary>
    private AqlTokenKind ReadPredicateHead()
    {
        if (!char.IsAsciiLetter(Current))
        {
            return ReadToken();
        }

        int begin = _offset;
        while (_offset < _text.Length && (AqlSyntax.IsIdentifierPart(Current) || Current == '.' || (Current == '-' && Next != '-')))
        {
            Advance();
        }

        return AqlSyntax.IsIdentifier(_text[begin.._offset]) ? AqlTokenKind.Identifier : AqlTokenKind.NodeId;
    }

    private AqlTokenKind ReadToken()
    {
        char c = Current;
        if (AqlSyntax.IsIdentifierStart(c))
        {
            AdvanceWhile(AqlSyntax.IsIdentifierPart);
            return AqlTokenKind.Identifier;
        }

        if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(Next)))
        {
            int length = NumberLength(_text.AsSpan(_offset));
            if (length > 0)
            {
                _offset += length;
                _column += length; // Numbers contain no line breaks.
                return AqlTokenKind.Number;
            }
        }

        switch (c)
        {
            case '\'' or '"':
                return ReadString();
            case '$':
                Advance();
                return AdvanceWhile(AqlSyntax.IsIdentifierPart) ? AqlTokenKind.Parameter : AqlTokenKind.MissingParameterName;
            case '<' or '>' or '!' when Next == '=':
                Advance();
                Advance();
                return c switch
                {
                    '<' => AqlTokenKind.LessOrEqual,
                    '>' => AqlTokenKind.GreaterOrEqual,
                    _ => AqlTokenKind.NotEqual,
                };
        }

        Advance();
        return c switch
        {
            '/' => AqlTokenKind.Slash,
            '[' => AqlTokenKind.LeftBracket,
            ']' => AqlTokenKind.RightBracket,
            '(' => AqlTokenKind.LeftParen,
            ')' => AqlTokenKind.RightParen,
            '{' => AqlTokenKind.LeftBrace,
            '}' => AqlTokenKind.RightBrace,
            ',' => AqlTokenKind.Comma,
            '*' => AqlTokenKind.Star,
            '-' => AqlTokenKind.Minus,
            '=' => AqlTokenKind.Equal,
            '<' => AqlTokenKind.Less,
            '>' => AqlTokenKind.Greater,
            _ => AqlTokenKind.UnexpectedCharacter,
        };
    }

    /// <summary>
    /// Finds the unsigned numeric prefix. AQL 1.1 §4 allows a leading dot in SCI_REAL; keep it invalid in plain
    /// numbers. An incomplete exponent is left for the next token.
    /// </summary>
    private static int NumberLength(ReadOnlySpan<char> text)
    {
        int whole = EndOfDigits(text, 0);
        int mantissa = whole;
        if (whole + 1 < text.Length && text[whole] == '.' && char.IsAsciiDigit(text[whole + 1]))
        {
            mantissa = EndOfDigits(text, whole + 1);
        }

        if (mantissa > 0 && mantissa < text.Length && text[mantissa] is 'e' or 'E')
        {
            int start = mantissa + 1;
            if (start < text.Length && text[start] is '+' or '-')
            {
                start++;
            }

            int end = EndOfDigits(text, start);
            if (end > start)
            {
                return end;
            }
        }

        return whole == 0 ? 0 : mantissa;
    }

    private static int EndOfDigits(ReadOnlySpan<char> text, int start)
    {
        while (start < text.Length && char.IsAsciiDigit(text[start]))
        {
            start++;
        }

        return start;
    }

    /// <summary>
    /// Reads a quoted string that ends on its line. A backslash before a quote or backslash escapes it; the grammar
    /// unescapes the span.
    /// </summary>
    private AqlTokenKind ReadString()
    {
        char quote = Current;
        Advance();
        while (_offset < _text.Length && Current is not ('\n' or '\r'))
        {
            char c = Current;
            if (c == quote)
            {
                Advance();
                return AqlTokenKind.String;
            }

            if (c == '\\' && Next is '\'' or '"' or '\\')
            {
                Advance();
            }

            Advance();
        }

        return AqlTokenKind.UnterminatedString;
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

    /// <summary>Advances while <paramref name="predicate"/> holds; true when at least one character was read.</summary>
    private bool AdvanceWhile(Func<char, bool> predicate)
    {
        int start = _offset;
        while (_offset < _text.Length && predicate(Current))
        {
            Advance();
        }

        return _offset > start;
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
}
