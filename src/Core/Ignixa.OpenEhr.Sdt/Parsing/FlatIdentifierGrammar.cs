// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics;
using Ignixa.OpenEhr.Sdt.Ast;
using Superpower;
using Superpower.Model;
using K = Ignixa.OpenEhr.Sdt.Parsing.FlatIdentifierTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Sdt.Parsing.FlatIdentifierTokenKind>;
using Match = Superpower.Parsers.Token;

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>
/// Predictive token grammar of a compact identifier list (see <see cref="FlatIdentifierSyntax"/>):
/// <c>row { ";" row } EOF</c>, <c>row = component "::" component "::" requiredId "::" component</c>. Committed like
/// <see cref="FlatKeyGrammar"/>: one-token decisions, an explicit row loop, the first unusable token ends the parse with
/// one positioned issue. One unit of work per token consumed is passed to <c>spend</c> before the token is taken, so a
/// spend that refuses stops the parse before the rows it would pay for are built. One instance parses one text; it is
/// not thread-safe.
/// </summary>
internal sealed class FlatIdentifierGrammar
{
    private static readonly TokenListParser<K, Lexeme>[] Terminals = [.. Enum.GetValues<K>().Select(kind => Match.EqualTo(kind))];

    private readonly int _end;
    private readonly Action<long> _spend;
    private readonly TokenListParser<K, FlatIdentifierRow> _row;
    private readonly TokenListParser<K, FlatIdentifierList> _list;

    /// <param name="end">The length of the text: where end-of-input issues point.</param>
    /// <param name="spend">Debits work units; a refusal it throws ends the parse.</param>
    public FlatIdentifierGrammar(int end, Action<long> spend)
    {
        _end = end;
        _spend = spend;
        _row = Row;
        _list = List;
    }

    /// <summary>Parses a whole list.</summary>
    /// <exception cref="FlatParseAbortedException">The text is malformed; carries the one issue.</exception>
    public FlatIdentifierList Parse(TokenList<K> tokens) => _list(tokens).Value;

    private TokenListParserResult<K, FlatIdentifierList> List(TokenList<K> input)
    {
        var rows = ImmutableArray.CreateBuilder<FlatIdentifierRow>();
        TokenListParserResult<K, FlatIdentifierRow> row = _row(input);
        rows.Add(row.Value);
        while (Peek(row.Remainder).Kind == K.RowSeparator)
        {
            row = _row(Take(K.RowSeparator, row.Remainder));
            rows.Add(row.Value);
        }

        Lexeme next = Peek(row.Remainder);
        if (next.Kind != K.End)
        {
            throw Refuse(next);
        }

        return TokenListParserResult.Value(new FlatIdentifierList(rows.DrainToImmutable(), new SdtSpan(0, _end)), input, row.Remainder);
    }

    private TokenListParserResult<K, FlatIdentifierRow> Row(TokenList<K> input)
    {
        int start = Peek(input) is { HasValue: true } first ? first.Position.Absolute : _end;
        (string? issuer, TokenList<K> remaining) = Component(input, required: false);
        (string? assigner, remaining) = Component(Separator(remaining), required: false);
        (string? id, remaining) = Component(Separator(remaining), required: true);
        (string? type, remaining) = Component(Separator(remaining), required: false);
        int end = remaining.IsAtEnd ? _end : remaining.ConsumeToken().Value.Position.Absolute;
        var row = new FlatIdentifierRow(issuer, assigner, id!, type, new SdtSpan(start, end - start));
        return TokenListParserResult.Value(row, input, remaining);
    }

    private (string? Text, TokenList<K> Remainder) Component(TokenList<K> input, bool required)
    {
        Lexeme token = Peek(input);
        if (token.Kind == K.Text)
        {
            return (token.ToStringValue(), Take(K.Text, input));
        }

        return required ? throw Refuse(token) : (null, input);
    }

    private TokenList<K> Separator(TokenList<K> input)
    {
        Lexeme token = Peek(input);
        return token.Kind == K.Separator ? Take(K.Separator, input) : throw Refuse(token);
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
            K.StrayColon or K.Misplaced => throw Refuse(token),
            K.InvalidCharacter => throw new FlatParseAbortedException(SdtIssueCodes.Refusal(
                SdtIssueCodes.InvalidCharacter, SdtIssueCodes.InvalidCharacterMessage, SdtIssueKind.Character, SpanOf(token))),
            K.RowLimit => throw new FlatParseAbortedException(SdtIssueCodes.LimitExceeded(SdtIssueCodes.ArrayLimit, SpanOf(token))),
            _ => token,
        };
    }

    private TokenList<K> Take(K kind, TokenList<K> input)
    {
        _spend(1);
        TokenListParserResult<K, Lexeme> result = Terminals[(int)kind](input);
        if (!result.HasValue)
        {
            throw new UnreachableException("The identifier list grammar consumed a token it had not peeked.");
        }

        return result.Remainder;
    }

    private SdtSpan SpanOf(Lexeme token) => token.HasValue ? new SdtSpan(token.Position.Absolute, token.Span.Length) : new SdtSpan(_end, 0);

    private FlatParseAbortedException Refuse(Lexeme token) =>
        new(SdtIssueCodes.Refusal(SdtIssueCodes.InvalidValue, SdtIssueCodes.InvalidValueMessage, SdtIssueKind.Identifier, SpanOf(token)));
}
