// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics;
using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Superpower;
using Superpower.Model;
using K = Ignixa.OpenEhr.Sdt.Parsing.FlatTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Sdt.Parsing.FlatTokenKind>;
using Match = Superpower.Parsers.Token;

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>
/// Predictive token grammar of the FLAT field language (design section 2), written from the specification prose:
/// <code>
/// key      = ( "ctx" "/" ctxField | root { "/" segment } ) tail EOF ;
/// root     = id ;   ctxField = word [ index ] ;   segment = ( id | "_" word ) [ index ] ;
/// tail     = { "|" suffix [ index ] } ;   suffix = word | "_type" ;
/// index    = ":" ( "0" | nonzero { digit } ) ;
/// </code>
/// Every decision reads one token (the context head two), and every production is committed: the first token that
/// cannot continue the key ends the parse with one positioned issue, never a Superpower expectation, a retry of
/// another production or backtracking. Repetition is an explicit loop. An invalid token from the tokenizer is reported
/// where the grammar reaches it, so the leftmost problem wins.
/// One instance parses one key; it is not thread-safe.
/// </summary>
internal sealed class FlatKeyGrammar
{
    // Shared context-free terminals; consumption always follows a peek, so they never fail.
    private static readonly TokenListParser<K, Lexeme>[] Terminals = [.. Enum.GetValues<K>().Select(kind => Match.EqualTo(kind))];

    private readonly int _end;
    private readonly int _maxIndex;
    private readonly TokenListParser<K, FlatSegment> _root;
    private readonly TokenListParser<K, FlatSegment> _segment;
    private readonly TokenListParser<K, FlatSegment> _contextField;
    private readonly TokenListParser<K, FlatSuffix> _suffix;
    private readonly TokenListParser<K, (int Value, SdtSpan Span)?> _optionalIndex;
    private readonly TokenListParser<K, ImmutableArray<FlatSuffix>> _tail;
    private readonly TokenListParser<K, FlatKeyExpression> _key;

    /// <param name="end">The length of the key: where end-of-input issues point.</param>
    /// <param name="maxIndex">The largest index accepted, inclusive.</param>
    public FlatKeyGrammar(int end, int maxIndex)
    {
        _end = end;
        _maxIndex = maxIndex;
        _optionalIndex = OptionalIndex;
        _root = Segment(SegmentRole.Root);
        _segment = Segment(SegmentRole.Path);
        _contextField = Segment(SegmentRole.ContextField);
        _suffix = Suffix;
        _tail = Tail;
        _key = Key;
    }

    private enum SegmentRole
    {
        Root,
        Path,
        ContextField,
    }

    /// <summary>Gets one unit per token consumed and per character a name or index check reads.</summary>
    public long WorkUnits { get; private set; }

    /// <summary>Parses a whole key.</summary>
    /// <exception cref="FlatParseAbortedException">The key is malformed; carries the one issue.</exception>
    public FlatKeyExpression Parse(TokenList<K> tokens) => _key(tokens).Value;

    /// <summary>
    /// Parses one STRUCTURED property name to end of input: a root, a context field, or a path segment or tail of
    /// suffixes (Simplified Formats 4.4). The same productions as a key; a <c>/</c> is never part of a property.
    /// </summary>
    /// <exception cref="FlatParseAbortedException">The name is malformed; carries the one issue.</exception>
    public StructuredPropertyName ParseProperty(TokenList<K> tokens, StructuredPropertyRole role)
    {
        if (role == StructuredPropertyRole.Segment && Peek(tokens).Kind == K.Pipe)
        {
            TokenListParserResult<K, ImmutableArray<FlatSuffix>> tail = _tail(tokens);
            AtEnd(tail.Remainder, afterSuffix: true);
            return new StructuredPropertyName(null, tail.Value);
        }

        TokenListParser<K, FlatSegment> production = role switch
        {
            StructuredPropertyRole.Root => _root,
            StructuredPropertyRole.ContextField => _contextField,
            _ => _segment,
        };
        TokenListParserResult<K, FlatSegment> segment = production(tokens);
        AtEnd(segment.Remainder, afterSuffix: false);
        return new StructuredPropertyName(segment.Value, []);
    }

    private TokenListParserResult<K, FlatKeyExpression> Key(TokenList<K> input) =>
        IsContextHead(input) ? ContextKey(input) : CompositionKey(input);

    private TokenListParserResult<K, FlatKeyExpression> CompositionKey(TokenList<K> input)
    {
        TokenListParserResult<K, FlatSegment> root = _root(input);
        var segments = ImmutableArray.CreateBuilder<FlatSegment>();
        TokenList<K> remaining = root.Remainder;
        while (Peek(remaining).Kind == K.Slash)
        {
            TokenListParserResult<K, FlatSegment> segment = _segment(Take(K.Slash, remaining));
            segments.Add(segment.Value);
            remaining = segment.Remainder;
        }

        TokenListParserResult<K, ImmutableArray<FlatSuffix>> tail = _tail(remaining);
        TokenList<K> end = AtEnd(tail.Remainder, afterSuffix: !tail.Value.IsEmpty);
        var key = new FlatCompositionKey(root.Value, segments.DrainToImmutable(), tail.Value, new SdtSpan(0, _end));
        return TokenListParserResult.Value<K, FlatKeyExpression>(key, input, end);
    }

    private TokenListParserResult<K, FlatKeyExpression> ContextKey(TokenList<K> input)
    {
        TokenListParserResult<K, FlatSegment> field = _contextField(Take(K.Slash, Take(K.Name, input)));
        TokenListParserResult<K, ImmutableArray<FlatSuffix>> tail = _tail(field.Remainder);
        TokenList<K> end = AtEnd(tail.Remainder, afterSuffix: !tail.Value.IsEmpty);
        var key = new FlatContextKey(field.Value, tail.Value, new SdtSpan(0, _end));
        return TokenListParserResult.Value<K, FlatKeyExpression>(key, input, end);
    }

    // "ctx" opens a context key only when a '/' follows; otherwise it is an ordinary root (the EBNF's first choice
    // needs the slash). Two-token lookahead, no retry. An invalid second token is reported by the root production.
    private static bool IsContextHead(TokenList<K> input)
    {
        if (input.IsAtEnd)
        {
            return false;
        }

        TokenListParserResult<K, Lexeme> first = input.ConsumeToken();
        return first.Value.Kind == K.Name
            && first.Value.Span.EqualsValue(FlatKeySyntax.ContextPrefix)
            && !first.Remainder.IsAtEnd
            && first.Remainder.ConsumeToken().Value.Kind == K.Slash;
    }

    private TokenListParser<K, FlatSegment> Segment(SegmentRole role) => input =>
    {
        Lexeme name = Peek(input);
        if (name.Kind is not (K.Name or K.NameLimit))
        {
            throw Refuse(SdtIssueCodes.InvalidSegment, SdtIssueCodes.InvalidSegmentMessage, SdtIssueKind.Segment, name);
        }

        ReadOnlySpan<char> text = Text(name);
        WorkUnits += text.Length;
        bool isRmAttribute = role == SegmentRole.Path && text[0] == FlatKeySyntax.RmAttributeMarker;
        ReadOnlySpan<char> spelled = isRmAttribute ? text[1..] : text;
        CheckWidth(spelled.Length, name.Position.Absolute + (text.Length - spelled.Length));
        bool valid = role == SegmentRole.ContextField || isRmAttribute ? FlatKeySyntax.IsWord(spelled) : FlatKeySyntax.IsId(spelled);
        if (!valid)
        {
            throw Refuse(SdtIssueCodes.InvalidSegment, SdtIssueCodes.InvalidSegmentMessage, SdtIssueKind.Segment, name);
        }

        TokenList<K> remaining = Take(K.Name, input);
        (int Value, SdtSpan Span)? index = null;
        if (role != SegmentRole.Root)
        {
            TokenListParserResult<K, (int Value, SdtSpan Span)?> indexed = _optionalIndex(remaining);
            (index, remaining) = (indexed.Value, indexed.Remainder);
        }

        var segment = new FlatSegment(spelled.ToString(), isRmAttribute, index?.Value, Through(name, index), index?.Span);
        return TokenListParserResult.Value(segment, input, remaining);
    };

    private TokenListParserResult<K, ImmutableArray<FlatSuffix>> Tail(TokenList<K> input)
    {
        var suffixes = ImmutableArray.CreateBuilder<FlatSuffix>();
        TokenList<K> remaining = input;
        while (Peek(remaining).Kind == K.Pipe)
        {
            TokenListParserResult<K, FlatSuffix> suffix = _suffix(Take(K.Pipe, remaining));
            suffixes.Add(suffix.Value);
            remaining = suffix.Remainder;
        }

        return TokenListParserResult.Value(suffixes.DrainToImmutable(), input, remaining);
    }

    private TokenListParserResult<K, FlatSuffix> Suffix(TokenList<K> input)
    {
        Lexeme name = Peek(input);
        WorkUnits += name.Span.Length;
        if (name.Kind is K.Name or K.NameLimit)
        {
            CheckWidth(name.Span.Length, name.Position.Absolute);
        }

        if (name.Kind != K.Name || !FlatKeySyntax.IsSuffixName(Text(name)))
        {
            throw Refuse(SdtIssueCodes.InvalidSuffix, SdtIssueCodes.InvalidSuffixMessage, SdtIssueKind.Suffix, name);
        }

        TokenListParserResult<K, (int Value, SdtSpan Span)?> index = _optionalIndex(Take(K.Name, input));
        var suffix = new FlatSuffix(name.ToStringValue(), index.Value?.Value, Through(name, index.Value), index.Value?.Span);
        return TokenListParserResult.Value(suffix, input, index.Remainder);
    }

    private TokenListParserResult<K, (int Value, SdtSpan Span)?> OptionalIndex(TokenList<K> input)
    {
        if (Peek(input).Kind != K.Colon)
        {
            return TokenListParserResult.Value<K, (int Value, SdtSpan Span)?>(null, input, input);
        }

        TokenList<K> afterColon = Take(K.Colon, input);
        Lexeme digits = Peek(afterColon);
        if (digits.Kind != K.Decimal)
        {
            throw Refuse(SdtIssueCodes.InvalidIndex, SdtIssueCodes.InvalidIndexMessage, SdtIssueKind.Index, digits);
        }

        (int Value, SdtSpan Span)? index = (ReadIndex(digits), SpanOf(digits));
        return TokenListParserResult.Value(index, input, Take(K.Decimal, afterColon));
    }

    /// <summary>
    /// Reads <c>"0" | nonzero { digit }</c> in one pass. Each digit is checked against the cap before the multiply and
    /// add, so no run of digits can overflow; past the cap only the syntax is still checked, and a malformed run is an
    /// <c>invalid-index</c> rather than a limit.
    /// </summary>
    private int ReadIndex(Lexeme token)
    {
        ReadOnlySpan<char> digits = Text(token);
        int value = 0;
        bool overLimit = false;
        for (int i = 0; i < digits.Length; i++)
        {
            WorkUnits++;
            int digit = digits[i] - '0';
            if ((uint)digit > 9 || (i == 0 && digit == 0 && digits.Length > 1))
            {
                throw Refuse(SdtIssueCodes.InvalidIndex, SdtIssueCodes.InvalidIndexMessage, SdtIssueKind.Index, token);
            }

            overLimit = overLimit || digit > _maxIndex || value > (_maxIndex - digit) / 10;
            if (!overLimit)
            {
                value = (value * 10) + digit;
            }
        }

        return overLimit ? throw new FlatParseAbortedException(SdtIssueCodes.LimitExceeded(SdtIssueCodes.IndexLimit, SpanOf(token))) : value;
    }

    // After the key's last part only end of input may follow. A ':' there is a second or forbidden index; a '/' is a
    // segment after a suffix, or a second field of a context key.
    private TokenList<K> AtEnd(TokenList<K> input, bool afterSuffix)
    {
        Lexeme token = Peek(input);
        return token.Kind switch
        {
            K.End => input,
            K.Colon => throw Refuse(SdtIssueCodes.InvalidIndex, SdtIssueCodes.InvalidIndexMessage, SdtIssueKind.Index, token),
            K.Slash when afterSuffix => throw Refuse(SdtIssueCodes.InvalidSuffix, SdtIssueCodes.InvalidSuffixMessage, SdtIssueKind.Suffix, token),
            K.Slash => throw Refuse(SdtIssueCodes.InvalidSegment, SdtIssueCodes.InvalidSegmentMessage, SdtIssueKind.Segment, token),

            // Names and decimals absorb every adjacent name character, and the loops consume every '|'.
            _ => throw new UnreachableException("The FLAT key grammar reached an impossible token sequence."),
        };
    }

    /// <summary>The next token, or the empty end token; an invalid token ends the parse with its issue.</summary>
    private Lexeme Peek(TokenList<K> input)
    {
        if (input.IsAtEnd)
        {
            return Lexeme.Empty;
        }

        Lexeme token = input.ConsumeToken().Value;
        return token.Kind switch
        {
            K.InvalidCharacter => throw Refuse(SdtIssueCodes.InvalidCharacter, SdtIssueCodes.InvalidCharacterMessage, SdtIssueKind.Character, token),
            K.SegmentLimit => throw new FlatParseAbortedException(SdtIssueCodes.LimitExceeded(SdtIssueCodes.SegmentLimit, SpanOf(token))),
            K.SuffixLimit => throw new FlatParseAbortedException(SdtIssueCodes.LimitExceeded(SdtIssueCodes.SuffixLimit, SpanOf(token))),
            _ => token,
        };
    }

    private TokenList<K> Take(K kind, TokenList<K> input)
    {
        TokenListParserResult<K, Lexeme> result = Terminals[(int)kind](input);
        if (!result.HasValue)
        {
            throw new UnreachableException("The FLAT key grammar consumed a token it had not peeked.");
        }

        WorkUnits++;
        return result.Remainder;
    }

    // A segment, root, context field or suffix is an identifier (SdtIdentifiers.MaxLength), checked on its span before
    // any string of it is built; its '_' marker and index are not part of it. The excess is reported, as for a whole key,
    // as far as it was read: a NameLimit token holds only the first FlatKeyTokenizer.MaxNameUnits code units of its run,
    // always over the limit, so its excess span is at most two units.
    private static void CheckWidth(int length, int start)
    {
        if (length > SdtIdentifiers.MaxLength)
        {
            var excess = new SdtSpan(start + SdtIdentifiers.MaxLength, length - SdtIdentifiers.MaxLength);
            throw new FlatParseAbortedException(SdtIssueCodes.LimitExceeded(SdtIssueCodes.KeyLengthLimit, excess));
        }
    }

    private static ReadOnlySpan<char> Text(Lexeme token) => token.Span.Source.AsSpan(token.Position.Absolute, token.Span.Length);

    private SdtSpan SpanOf(Lexeme token) => token.HasValue ? new SdtSpan(token.Position.Absolute, token.Span.Length) : new SdtSpan(_end, 0);

    private static SdtSpan Through(Lexeme name, (int Value, SdtSpan Span)? index) =>
        new(name.Position.Absolute, (index?.Span.End ?? name.Position.Absolute + name.Span.Length) - name.Position.Absolute);

    private FlatParseAbortedException Refuse(string code, string message, SdtIssueKind kind, Lexeme token) =>
        new(SdtIssueCodes.Refusal(code, message, kind, SpanOf(token)));
}
