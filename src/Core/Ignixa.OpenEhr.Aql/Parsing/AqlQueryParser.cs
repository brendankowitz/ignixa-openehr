// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// LL(1) recursive-descent parser for the supported AQL subset; one instance parses one query. It never
/// backtracks, so time is linear in the input. Recursion has two independently bounded families, each limited to
/// <see cref="AqlParser.MaxNestingDepth"/> levels: parentheses, NOT, and CONTAINS share one counter; predicates nested
/// inside predicate paths use the other. AND/OR chains are n-ary and add no depth. The first error throws
/// <see cref="ParseAbortedException"/>.
/// </summary>
internal sealed class AqlQueryParser
{
    private static readonly BigInteger MaxDecimalSignificand = (BigInteger.One << 96) - 1;

    private readonly AqlLexer _lexer;
    private Token _current;
    private Token? _peeked;
    private int _depth;
    private int _predicateDepth;

    public AqlQueryParser(string text)
    {
        _lexer = new AqlLexer(text);
        Advance();
    }

    public AqlQuery ParseQuery()
    {
        AqlPosition start = _current.Position;
        AqlSelect select = ParseSelect();
        AqlClassExpression from = ParseFrom();
        AqlCondition? where = AcceptKeyword("WHERE") ? ParseOrCondition() : null;
        ImmutableArray<AqlOrderBy> orderBy = ParseOrderBy();
        (int? limit, int? offset) = ParseLimit(select.Top is not null);
        if (_current.Kind != TokenKind.End)
        {
            throw Syntax($"Unexpected {_current.Describe()}; expected end of query.", _current.Position);
        }

        return new AqlQuery(select, from, where, orderBy, limit, offset, start);
    }

    private static ParseAbortedException Syntax(string message, AqlPosition position) =>
        new ParseAbortedException(new AqlIssue(AqlIssueKind.Syntax, message, position));

    private static ParseAbortedException Unsupported(string construct, string message, AqlPosition position) =>
        new ParseAbortedException(new AqlIssue(AqlIssueKind.Unsupported, message, position, construct));

    private static ParseAbortedException UnsupportedFunction(Token name)
    {
        string function = name.Text.ToUpperInvariant();
        return Unsupported($"{function}() function", $"{function}() is not supported here.", name.Position);
    }

    private static AqlEhrIdPredicate ToEhrId(AqlPredicate predicate)
    {
        if (predicate is { ArchetypeNodeId: null, Comparisons: [{ Operator: AqlComparisonOperator.Equal } comparison] }
            && comparison.Path.IsPlainPath("ehr_id", "value")
            && comparison.Value is AqlStringLiteral or AqlParameter)
        {
            return new AqlEhrIdPredicate(comparison.Path, comparison.Value, predicate.Position);
        }

        throw Unsupported(
            "EHR predicate other than ehr_id/value",
            "EHR supports only the predicate [ehr_id/value = 'id' | $parameter].",
            predicate.Position);
    }

    /// <summary>
    /// Maps a FROM class predicate to its archetype id. The shorthand <c>[archetypeId]</c> / <c>[$p]</c> (which the
    /// unquoted standard form <c>[archetype_node_id = archetypeId]</c> already parses to) and exactly the standard
    /// equivalent <c>[archetype_node_id = 'archetypeId' | $p]</c> are accepted; any other form, including
    /// extra comparisons or another operator, is unsupported.
    /// </summary>
    private static AqlOperand ToArchetypeId(AqlPredicate predicate)
    {
        if (predicate is { NameValue: null, Comparisons.IsEmpty: true, ArchetypeNodeId: AqlParameter or AqlNodeId { IsArchetypeId: true } })
        {
            return predicate.ArchetypeNodeId;
        }

        if (predicate is { ArchetypeNodeId: null, Comparisons: [{ Operator: AqlComparisonOperator.Equal } comparison] }
            && comparison.Path.IsPlainPath("archetype_node_id"))
        {
            switch (comparison.Value)
            {
                case AqlParameter parameter:
                    return parameter;
                case AqlStringLiteral literal when AqlSyntax.IsArchetypeId(literal.Value):
                    return new AqlNodeId(literal.Value, literal.Position);
            }
        }

        throw Unsupported(
            "class predicate other than archetype id",
            "A FROM class supports only an archetype id or parameter predicate.",
            predicate.Position);
    }

    private static AqlLiteral ParseNumber(string text, AqlPosition position)
    {
        if (HasExponent(text))
        {
            throw UnsupportedExponent(text, position);
        }

        if (text.Contains('.', StringComparison.Ordinal))
        {
            if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal real))
            {
                throw Syntax($"Real literal {text} is out of range.", position);
            }

            return IsExactDecimal(text)
                ? new AqlRealLiteral(real, position)
                : throw Unsupported(
                    "real literal beyond decimal precision",
                    $"Real literal {text} has more precision than a decimal holds (28 fractional digits, 96-bit significand); it would be rounded.",
                    position);
        }

        return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer)
            ? new AqlIntegerLiteral(integer, position)
            : throw Syntax($"Integer literal {text} is out of range.", position);
    }

    /// <summary>True when the lexer's number text carries an exponent: only a number token can contain 'e' or 'E'.</summary>
    private static bool HasExponent(string text) => text.AsSpan().IndexOfAny('e', 'E') >= 0;

    private static ParseAbortedException UnsupportedExponent(string text, AqlPosition position) =>
        Unsupported("exponent notation", $"Number {text} uses exponent notation, which is not supported; write the value out in full.", position);

    /// <summary>
    /// True when <paramref name="text"/> (lexer form <c>-?digits.digits</c>) has a decimal representation with no
    /// rounding: at most 28 significant fractional digits and a significand below 2^96. Trailing fractional zeros do
    /// not count, so <c>1.000…0</c> stays exact however many zeros it has.
    /// </summary>
    private static bool IsExactDecimal(string text)
    {
        ReadOnlySpan<char> unsigned = text.AsSpan().TrimStart('-');
        int dot = unsigned.IndexOf('.');
        ReadOnlySpan<char> fraction = unsigned[(dot + 1)..].TrimEnd('0');
        string significand = string.Concat(unsigned[..dot], fraction).TrimStart('0');
        return fraction.Length <= 28
            && (significand.Length < 29
                || (significand.Length == 29 && BigInteger.Parse(significand, CultureInfo.InvariantCulture) <= MaxDecimalSignificand));
    }

    private static bool IsComparisonOperator(TokenKind kind) =>
        kind is TokenKind.Equal or TokenKind.NotEqual or TokenKind.Less or TokenKind.LessOrEqual or TokenKind.Greater or TokenKind.GreaterOrEqual;

    private static Token Read(Token token) =>
        token.Kind == TokenKind.Invalid ? throw Syntax(token.Text, token.Position) : token;

    private AqlSelect ParseSelect()
    {
        Token select = _current;
        ExpectKeyword("SELECT");
        bool distinct = AcceptKeyword("DISTINCT");
        AqlTop? top = _current.IsKeyword("TOP") ? ParseTop() : null;

        ImmutableArray<AqlColumn>.Builder columns = ImmutableArray.CreateBuilder<AqlColumn>();
        do
        {
            columns.Add(ParseColumn());
        }
        while (Accept(TokenKind.Comma));

        return new AqlSelect(distinct, top, columns.ToImmutable(), select.Position);
    }

    /// <summary>
    /// Parses <c>TOP n [FORWARD | BACKWARD]</c>. Neither direction word is reserved, so it is a direction only when
    /// what follows cannot continue a column starting with it: <c>TOP 3 forward FROM COMPOSITION forward</c> selects
    /// the variable <c>forward</c>.
    /// </summary>
    private AqlTop ParseTop()
    {
        Token top = _current;
        Advance();
        int count = ParseCount("TOP", minimum: 1);
        AqlTopDirection? direction = null;
        if ((_current.IsKeyword("FORWARD") || _current.IsKeyword("BACKWARD"))
            && Peek() is var next
            && next.Kind is not (TokenKind.Slash or TokenKind.LeftBracket or TokenKind.Comma)
            && !next.IsKeyword("AS")
            && !next.IsKeyword("FROM"))
        {
            direction = _current.IsKeyword("FORWARD") ? AqlTopDirection.Forward : AqlTopDirection.Backward;
            Advance();
        }

        return new AqlTop(count, direction, top.Position);
    }

    private AqlColumn ParseColumn()
    {
        Token start = _current;
        IAqlColumnExpression expression;
        if (IsFunctionCall())
        {
            expression = IsAggregateName(start)
                ? ParseAggregate()
                : ParseFunctionCall();
        }
        else if (start.Kind == TokenKind.Parameter)
        {
            throw Unsupported("parameter column", "A parameter is not supported as a column; select a literal or path.", start.Position);
        }
        else if (StartsLiteralOrParameter())
        {
            expression = (AqlLiteral)ParseLiteralOrParameter()!;
        }
        else
        {
            expression = ParseIdentifiedPath();
        }

        string? alias = null;
        AqlPosition aliasPosition = AqlPosition.None;
        if (AcceptKeyword("AS"))
        {
            if (_current.Kind != TokenKind.Identifier || !AqlSyntax.IsVariableName(_current.Text))
            {
                throw Syntax($"Expected an alias after AS, found {_current.Describe()}.", _current.Position);
            }

            alias = _current.Text;
            aliasPosition = _current.Position;
            Advance();
        }

        return new AqlColumn(expression, alias, start.Position, aliasPosition);
    }

    private AqlAggregate ParseAggregate()
    {
        Token name = _current;
        AqlAggregateFunction function = name.Text.ToUpperInvariant() switch
        {
            "COUNT" => AqlAggregateFunction.Count,
            "MIN" => AqlAggregateFunction.Min,
            "MAX" => AqlAggregateFunction.Max,
            "SUM" => AqlAggregateFunction.Sum,
            "AVG" => AqlAggregateFunction.Avg,
            _ => throw UnsupportedFunction(name),
        };
        Advance();
        Advance();
        Token distinctToken = _current;
        bool distinct = AcceptKeyword("DISTINCT");
        if (distinct && function != AqlAggregateFunction.Count)
        {
            throw Syntax("DISTINCT is only valid in COUNT.", distinctToken.Position);
        }

        AqlIdentifiedPath? argument = null;
        if (_current.Kind == TokenKind.Star)
        {
            if (function != AqlAggregateFunction.Count || distinct)
            {
                throw Syntax("'*' is only valid as COUNT(*).", _current.Position);
            }

            Advance();
        }
        else
        {
            argument = ParseIdentifiedPath();
        }

        Expect(TokenKind.RightParen, "')'");
        return new AqlAggregate(function, argument, distinct, name.Position);
    }

    private static bool IsAggregateName(Token name) =>
        name.IsKeyword("COUNT") || name.IsKeyword("MIN") || name.IsKeyword("MAX") || name.IsKeyword("SUM") || name.IsKeyword("AVG");

    /// <summary>
    /// Parses a built-in function call; the current token is its name and the next is '('. Each call is one level of
    /// the shared nesting depth, as a parenthesis is. Arguments are literals, parameters, identified paths, and nested
    /// built-in calls; an aggregate or unknown function, here or nested, is unsupported.
    /// </summary>
    private AqlFunctionCall ParseFunctionCall()
    {
        Token name = _current;
        if (!AqlFunctionCall.TryParseName(name.Text, out AqlFunction function))
        {
            throw UnsupportedFunction(name);
        }

        Enter(name);
        Advance();
        Advance();
        ImmutableArray<AqlOperand>.Builder arguments = ImmutableArray.CreateBuilder<AqlOperand>();
        if (_current.Kind != TokenKind.RightParen)
        {
            do
            {
                Token argument = _current;
                if (argument.Kind == TokenKind.RightParen)
                {
                    throw Syntax($"Expected a function argument, found {argument.Describe()}.", argument.Position);
                }

                if (function == AqlFunction.Terminology && argument.Kind is not (TokenKind.String or TokenKind.Parameter))
                {
                    throw Syntax($"TERMINOLOGY arguments are strings or parameters, found {argument.Describe()}.", argument.Position);
                }

                arguments.Add(IsFunctionCall() ? ParseFunctionCall() : ParseLiteralOrParameter() ?? ParseIdentifiedPath());
            }
            while (Accept(TokenKind.Comma));
        }

        if (_current.Kind != TokenKind.RightParen)
        {
            throw Syntax($"Expected ',' or ')', found {_current.Describe()}.", _current.Position);
        }

        // Validate before Advance: lexing the next token can throw and would mask this issue.
        string? arityMismatch = AqlFunctionCall.DescribeArityMismatch(function, arguments.Count);
        if (arityMismatch is not null)
        {
            throw Syntax(arityMismatch, name.Position);
        }

        Advance();
        Exit();
        return new AqlFunctionCall(function, arguments.ToImmutable(), name.Position);
    }

    private AqlClassExpression ParseFrom()
    {
        ExpectKeyword("FROM");
        AqlContainment root = ParseContainmentOr();
        return root as AqlClassExpression
            ?? throw Unsupported(
                "multiple FROM roots",
                "FROM has a single root class; combine classes beneath it with CONTAINS.",
                root.Position);
    }

    private AqlContainment ParseContainmentOr()
    {
        AqlContainment first = ParseContainmentAnd();
        if (!_current.IsKeyword("OR"))
        {
            return first;
        }

        ImmutableArray<AqlContainment>.Builder operands = ImmutableArray.CreateBuilder<AqlContainment>();
        operands.Add(first);
        while (AcceptKeyword("OR"))
        {
            operands.Add(ParseContainmentAnd());
        }

        return new AqlContainmentOr(operands.ToImmutable(), first.Position);
    }

    private AqlContainment ParseContainmentAnd()
    {
        AqlContainment first = ParseContainmentPrimary();
        if (!_current.IsKeyword("AND"))
        {
            return first;
        }

        ImmutableArray<AqlContainment>.Builder operands = ImmutableArray.CreateBuilder<AqlContainment>();
        operands.Add(first);
        while (AcceptKeyword("AND"))
        {
            operands.Add(ParseContainmentPrimary());
        }

        return new AqlContainmentAnd(operands.ToImmutable(), first.Position);
    }

    private AqlContainment ParseContainmentPrimary()
    {
        if (_current.Kind != TokenKind.LeftParen)
        {
            return ParseClassExpression();
        }

        Enter(_current);
        Advance();
        AqlContainment inner = ParseContainmentOr();
        Expect(TokenKind.RightParen, "')'");
        Exit();
        return inner;
    }

    private AqlClassExpression ParseClassExpression()
    {
        Token type = _current;
        if (type.Kind != TokenKind.Identifier || AqlSyntax.ReservedWords.Contains(type.Text))
        {
            throw Syntax($"Expected an RM class name, found {type.Describe()}.", type.Position);
        }

        Advance();
        string? variable = null;
        if (_current.Kind == TokenKind.Identifier && !AqlSyntax.ReservedWords.Contains(_current.Text))
        {
            if (!AqlSyntax.IsVariableName(_current.Text))
            {
                throw Syntax($"'{_current.Text}' is not a valid variable name.", _current.Position);
            }

            variable = _current.Text;
            Advance();
        }

        AqlOperand? archetypeId = null;
        AqlEhrIdPredicate? ehrId = null;
        AqlPredicate? standardPredicate = null;
        AqlVersionSelector? versionSelector = null;
        if (_current.Kind == TokenKind.LeftBracket)
        {
            Token open = _current;
            BeginPredicate(open);
            if (IsVersionSelector())
            {
                if (!type.IsKeyword("VERSION"))
                {
                    throw Unsupported(
                        "class predicate other than archetype id",
                        $"{_current.Text.ToUpperInvariant()} applies only to VERSION.",
                        open.Position);
                }

                versionSelector = _current.IsKeyword("LATEST_VERSION") ? AqlVersionSelector.LatestVersion : AqlVersionSelector.AllVersions;
                Advance();
                Advance();
                _predicateDepth--;
            }
            else
            {
                AqlPredicate predicate = ParsePredicateBody(open);
                if (type.IsKeyword("EHR"))
                {
                    ehrId = ToEhrId(predicate);
                }
                else if (type.IsKeyword("VERSION"))
                {
                    standardPredicate = AqlClassExpression.IsStandardPredicate(predicate)
                        ? predicate
                        : throw Unsupported(
                            "VERSION archetype predicate",
                            "VERSION takes LATEST_VERSION, ALL_VERSIONS, or a predicate on its own attributes, not an archetype id.",
                            predicate.Position);
                }
                else if (AqlClassExpression.IsStandardPredicate(predicate))
                {
                    standardPredicate = predicate;
                }
                else
                {
                    archetypeId = ToArchetypeId(predicate);
                }
            }
        }

        if (_current.IsKeyword("NOT") && Peek().IsKeyword("CONTAINS"))
        {
            throw Unsupported("NOT CONTAINS", "NOT CONTAINS is not supported.", _current.Position);
        }

        AqlContainment? contains = null;
        if (_current.IsKeyword("CONTAINS"))
        {
            Enter(_current);
            Advance();
            contains = ParseContainmentOr();
            Exit();
        }

        return new AqlClassExpression(type.Text, variable, archetypeId, ehrId, standardPredicate, versionSelector, contains, type.Position);
    }

    /// <summary>
    /// True at <c>LATEST_VERSION]</c> or <c>ALL_VERSIONS]</c>, the whole of a version selector predicate. Neither word is
    /// reserved, so anything else after it (such as <c>/a = 1</c>) is an ordinary comparison path.
    /// </summary>
    private bool IsVersionSelector() =>
        (_current.IsKeyword("LATEST_VERSION") || _current.IsKeyword("ALL_VERSIONS")) && Peek().Kind == TokenKind.RightBracket;

    private AqlCondition ParseOrCondition()
    {
        AqlCondition first = ParseAndCondition();
        if (!_current.IsKeyword("OR"))
        {
            return first;
        }

        ImmutableArray<AqlCondition>.Builder operands = ImmutableArray.CreateBuilder<AqlCondition>();
        operands.Add(first);
        while (AcceptKeyword("OR"))
        {
            operands.Add(ParseAndCondition());
        }

        return new AqlOr(operands.ToImmutable(), first.Position);
    }

    private AqlCondition ParseAndCondition()
    {
        AqlCondition first = ParseUnaryCondition();
        if (!_current.IsKeyword("AND"))
        {
            return first;
        }

        ImmutableArray<AqlCondition>.Builder operands = ImmutableArray.CreateBuilder<AqlCondition>();
        operands.Add(first);
        while (AcceptKeyword("AND"))
        {
            operands.Add(ParseUnaryCondition());
        }

        return new AqlAnd(operands.ToImmutable(), first.Position);
    }

    private AqlCondition ParseUnaryCondition()
    {
        Token start = _current;
        if (start.IsKeyword("NOT"))
        {
            Enter(start);
            Advance();
            AqlCondition operand = ParseUnaryCondition();
            Exit();
            return new AqlNot(operand, start.Position);
        }

        if (start.IsKeyword("EXISTS"))
        {
            Advance();
            return new AqlExists(ParseIdentifiedPath(), start.Position);
        }

        if (start.Kind == TokenKind.LeftParen)
        {
            Enter(start);
            Advance();
            AqlCondition inner = ParseOrCondition();
            Expect(TokenKind.RightParen, "')'");
            Exit();
            return inner;
        }

        return ParseComparisonCondition();
    }

    private AqlCondition ParseComparisonCondition()
    {
        Token start = _current;
        if (StartsLiteralOrParameter())
        {
            throw Syntax($"Expected an identified path on the left of a condition, found {start.Describe()}.", start.Position);
        }

        if (IsFunctionCall())
        {
            return ParseFunctionLeftComparison();
        }

        AqlIdentifiedPath left = ParseIdentifiedPath();
        if (AcceptKeyword("LIKE"))
        {
            Token pattern = _current;
            AqlOperand? value = ParseLiteralOrParameter();
            return value is AqlStringLiteral or AqlParameter
                ? new AqlLike(left, value, start.Position)
                : throw Syntax($"LIKE takes a string or parameter pattern, found {pattern.Describe()}.", pattern.Position);
        }

        if (AcceptKeyword("MATCHES"))
        {
            return ParseMatches(left, start.Position);
        }

        AqlComparisonOperator comparisonOperator = ParseComparisonOperator()
            ?? throw Syntax($"Expected a comparison operator, LIKE, or MATCHES, found {_current.Describe()}.", _current.Position);
        AqlOperand right = ParseComparisonRight();
        return right is AqlFunctionCall
            ? new AqlFunctionComparison(left, comparisonOperator, right, start.Position)
            : new AqlComparison(left, comparisonOperator, right, start.Position);
    }

    /// <summary>
    /// Parses <c>function op operand</c>; the current token is the function name. LIKE and MATCHES take a path on the
    /// left only, and an aggregate is not a WHERE operand.
    /// </summary>
    private AqlFunctionComparison ParseFunctionLeftComparison()
    {
        Token start = _current;
        AqlFunctionCall left = ParseFunctionCall();
        if (_current.IsKeyword("LIKE") || _current.IsKeyword("MATCHES"))
        {
            throw Unsupported(
                "function with LIKE or MATCHES",
                "LIKE and MATCHES take an identified path on the left, not a function.",
                start.Position);
        }

        AqlComparisonOperator comparisonOperator = ParseComparisonOperator()
            ?? throw Syntax($"Expected a comparison operator after a function, found {_current.Describe()}.", _current.Position);
        return new AqlFunctionComparison(left, comparisonOperator, ParseComparisonRight(), start.Position);
    }

    private AqlOperand ParseComparisonRight() =>
        IsFunctionCall() ? ParseFunctionCall() : ParseLiteralOrParameter() ?? ParseIdentifiedPath();

    /// <summary>
    /// Parses the operand after MATCHES: a value list <c>{1, 'a', $p}</c>; a list holding TERMINOLOGY() calls, or a bare
    /// TERMINOLOGY() call; or a single URI <c>{terminology://...}</c>. A URI lexes as a token only here, so it is tried
    /// before '{' is consumed, while nothing after it has been read ahead. A malformed URI attempt (relative, or a bad
    /// percent escape) is a syntax issue with a fixed message at its start.
    /// </summary>
    private AqlCondition ParseMatches(AqlIdentifiedPath left, AqlPosition position)
    {
        if (IsFunctionCall())
        {
            return _current.IsKeyword("TERMINOLOGY")
                ? new AqlMatchesTerminology(left, [ParseFunctionCall()], position)
                : throw UnsupportedFunction(_current);
        }

        if (_current.Kind == TokenKind.LeftBrace && _peeked is null && _lexer.TryReadUri() is { } uri)
        {
            _current = Read(uri);
            Advance();
            Expect(TokenKind.RightBrace, "'}'");
            return new AqlMatchesUri(left, uri.Text, position);
        }

        Expect(TokenKind.LeftBrace, "'{' after MATCHES");
        ImmutableArray<AqlOperand>.Builder values = ImmutableArray.CreateBuilder<AqlOperand>();
        bool terminology = false;
        do
        {
            Token start = _current;
            if (IsFunctionCall())
            {
                if (!start.IsKeyword("TERMINOLOGY"))
                {
                    throw UnsupportedFunction(start);
                }

                values.Add(ParseFunctionCall());
                terminology = true;
                continue;
            }

            string expected = values.Count == 0 ? "a literal, parameter, URI, or TERMINOLOGY()" : "a literal, parameter, or TERMINOLOGY()";
            values.Add(ParseLiteralOrParameter() ?? throw Syntax($"Expected {expected} in MATCHES, found {start.Describe()}.", start.Position));
        }
        while (Accept(TokenKind.Comma));

        Expect(TokenKind.RightBrace, "'}'");
        return terminology
            ? new AqlMatchesTerminology(left, values.ToImmutable(), position)
            : new AqlMatches(left, values.ToImmutable(), position);
    }

    private ImmutableArray<AqlOrderBy> ParseOrderBy()
    {
        if (!AcceptKeyword("ORDER"))
        {
            return [];
        }

        ExpectKeyword("BY");
        ImmutableArray<AqlOrderBy>.Builder items = ImmutableArray.CreateBuilder<AqlOrderBy>();
        do
        {
            Token start = _current;
            AqlIdentifiedPath path = ParseIdentifiedPath();
            AqlSortDirection direction = AcceptKeyword("DESC") || AcceptKeyword("DESCENDING")
                ? AqlSortDirection.Descending
                : AqlSortDirection.Ascending;
            if (direction == AqlSortDirection.Ascending && !AcceptKeyword("ASC"))
            {
                AcceptKeyword("ASCENDING");
            }

            items.Add(new AqlOrderBy(path, direction, start.Position));
        }
        while (Accept(TokenKind.Comma));

        return items.ToImmutable();
    }

    private (int? Limit, int? Offset) ParseLimit(bool hasTop)
    {
        if (_current.IsKeyword("OFFSET"))
        {
            throw Syntax("OFFSET requires a preceding LIMIT.", _current.Position);
        }

        if (hasTop && _current.IsKeyword("LIMIT"))
        {
            throw Syntax("TOP cannot be combined with LIMIT; use one or the other.", _current.Position);
        }

        if (!AcceptKeyword("LIMIT"))
        {
            return (null, null);
        }

        int limit = ParseCount("LIMIT", minimum: 1);
        int? offset = AcceptKeyword("OFFSET") ? ParseCount("OFFSET", minimum: 0) : null;
        return (limit, offset);
    }

    private int ParseCount(string clause, int minimum)
    {
        Token token = _current;
        if (token.Kind == TokenKind.Number && HasExponent(token.Text))
        {
            throw UnsupportedExponent(token.Text, token.Position);
        }

        if (token.Kind == TokenKind.Minus && Peek() is { Kind: TokenKind.Number } digits && HasExponent(digits.Text))
        {
            // The sign is its own token, so the literal starts at the minus, as it does in a value.
            throw UnsupportedExponent("-" + digits.Text, token.Position);
        }

        if (token.Kind != TokenKind.Number
            || !int.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            || value < minimum)
        {
            throw Syntax($"{clause} takes an integer of at least {minimum}, found {token.Describe()}.", token.Position);
        }

        Advance();
        return value;
    }

    private AqlIdentifiedPath ParseIdentifiedPath()
    {
        Token variable = _current;
        if (IsFunctionCall())
        {
            throw UnsupportedFunction(variable);
        }

        if (variable.Kind != TokenKind.Identifier || !AqlSyntax.IsVariableName(variable.Text))
        {
            throw Syntax($"Expected a variable or identified path, found {variable.Describe()}.", variable.Position);
        }

        Advance();
        AqlPredicate? predicate = _current.Kind == TokenKind.LeftBracket ? ParsePredicate() : null;
        AqlPath? path = Accept(TokenKind.Slash) ? ParsePath() : null;
        return new AqlIdentifiedPath(variable.Text, predicate, path, variable.Position);
    }

    private AqlPath ParsePath()
    {
        AqlPosition start = _current.Position;
        ImmutableArray<AqlPathSegment>.Builder segments = ImmutableArray.CreateBuilder<AqlPathSegment>();
        do
        {
            Token attribute = _current;
            if (attribute.Kind != TokenKind.Identifier)
            {
                throw Syntax($"Expected an attribute name in path, found {attribute.Describe()}.", attribute.Position);
            }

            Advance();
            AqlPredicate? predicate = _current.Kind == TokenKind.LeftBracket ? ParsePredicate() : null;
            segments.Add(new AqlPathSegment(attribute.Text, predicate, attribute.Position));
        }
        while (Accept(TokenKind.Slash));

        return new AqlPath(segments.ToImmutable(), start);
    }

    /// <summary>
    /// Parses <c>[nodeId[, name] (and comparison)*]</c> or <c>[comparison (and comparison)*]</c>; the current
    /// token is '['. The token after '[' is read in predicate-head mode so node ids containing '.' or '-' lex whole.
    /// An identifier followed by '/', '[' or a comparison operator starts a comparison path, so its first segment may
    /// carry its own predicate; nesting is bounded by the predicate depth.
    /// </summary>
    private AqlPredicate ParsePredicate()
    {
        Token open = _current;
        BeginPredicate(open);
        return ParsePredicateBody(open);
    }

    /// <summary>Enters a predicate at '[' and reads the token after it in predicate-head mode.</summary>
    private void BeginPredicate(Token open)
    {
        CheckDepth(++_predicateDepth, open);
        Debug.Assert(_peeked is null, "The token after '[' must not have been read ahead.");
        _current = Read(_lexer.NextPredicateHeadToken());
    }

    /// <summary>Parses a predicate from its first token, after <see cref="BeginPredicate"/>, through ']'.</summary>
    private AqlPredicate ParsePredicateBody(Token open)
    {
        AqlOperand? nodeId = null;
        AqlOperand? name = null;
        ImmutableArray<AqlPredicateComparison>.Builder comparisons = ImmutableArray.CreateBuilder<AqlPredicateComparison>();
        if (IsStandardNodeIdHead())
        {
            nodeId = ParseStandardNodeIdHead(comparisons);
        }
        else if (_current.Kind == TokenKind.Identifier
            && (Peek().Kind is TokenKind.Slash or TokenKind.LeftBracket || IsComparisonOperator(Peek().Kind)))
        {
            comparisons.Add(ParsePredicateComparison());
        }
        else
        {
            nodeId = ParseNodeId();
            if (Accept(TokenKind.Comma))
            {
                name = ParsePredicateName();
            }
        }

        // At most one archetype node id constraint, in any form and either order: the shorthand, the standard
        // archetype_node_id equality with an unquoted node id, or the same with a quoted string or a parameter.
        bool nodeIdConstrained = nodeId is not null || comparisons.Any(comparison => comparison.ConstrainsArchetypeNodeId);
        while (AcceptKeyword("AND"))
        {
            if (!IsStandardNodeIdHead())
            {
                comparisons.Add(ParsePredicateComparison());
                continue;
            }

            int comparisonCount = comparisons.Count;
            AqlOperand? standardNodeId = ParseStandardNodeIdHead(comparisons);
            AqlOperand? constrainingValue = standardNodeId
                ?? (comparisons.Count > comparisonCount && comparisons[^1].ConstrainsArchetypeNodeId ? comparisons[^1].Value : null);
            if (constrainingValue is null)
            {
                continue;
            }

            if (nodeIdConstrained)
            {
                throw Unsupported(
                    "multiple archetype node ids in predicate",
                    "A predicate may constrain the archetype node id only once.",
                    constrainingValue.Position);
            }

            nodeIdConstrained = true;
            nodeId ??= standardNodeId;
        }

        if (_current.IsKeyword("OR"))
        {
            throw Unsupported("OR in predicate", "OR is not supported inside a predicate.", _current.Position);
        }

        Expect(TokenKind.RightBracket, "']'");
        _predicateDepth--;
        return new AqlPredicate(nodeId, name, comparisons.ToImmutable(), open.Position);
    }

    /// <summary>
    /// Parses the conjunct <c>archetype_node_id = value</c>, at the head or after any <c>and</c>; the current token is
    /// the attribute and the next is '='. This is the standard form of the shorthand <c>[at0042]</c>, so an unquoted
    /// node id or archetype id, read in predicate-head mode to lex whole, becomes the predicate's node id; conjunct
    /// order does not matter, and the node id renders first. Any other value stays an ordinary comparison, so a bare
    /// name is still reported as an unquoted value and quoted values keep their literal type.
    /// </summary>
    /// <returns>The node id, or <see langword="null"/> after adding the head to <paramref name="comparisons"/>.</returns>
    private AqlOperand? ParseStandardNodeIdHead(ImmutableArray<AqlPredicateComparison>.Builder comparisons)
    {
        Token attribute = _current;
        Advance();
        Debug.Assert(_peeked is null, "The token after '=' must not have been read ahead.");
        _current = Read(_lexer.NextPredicateHeadToken());
        Token value = _current;
        if (IsNodeId(value))
        {
            Advance();
            return new AqlNodeId(value.Text, value.Position);
        }

        AqlPath path = new AqlPath([new AqlPathSegment(attribute.Text, null, attribute.Position)], attribute.Position);
        comparisons.Add(new AqlPredicateComparison(path, AqlComparisonOperator.Equal, ParsePredicateValue(), attribute.Position));
        return null;
    }

    private bool IsStandardNodeIdHead() =>
        _current.Kind == TokenKind.Identifier && _current.Text == "archetype_node_id" && Peek().Kind == TokenKind.Equal;

    private AqlOperand ParseNodeId()
    {
        Token token = _current;
        if (token.Kind == TokenKind.Parameter)
        {
            Advance();
            return new AqlParameter(token.Text, token.Position);
        }

        if (IsNodeId(token))
        {
            Advance();
            return new AqlNodeId(token.Text, token.Position);
        }

        throw Syntax(
            $"Expected an archetype node id, archetype id, parameter, or path in predicate, found {token.Describe()}.",
            token.Position);
    }

    private static bool IsNodeId(Token token) =>
        token.Kind is TokenKind.Identifier or TokenKind.NodeId && (AqlSyntax.IsAtCode(token.Text) || AqlSyntax.IsArchetypeId(token.Text));

    private AqlOperand ParsePredicateName()
    {
        Token token = _current;
        switch (token.Kind)
        {
            case TokenKind.String:
                Advance();
                return new AqlStringLiteral(token.Text, token.Position);
            case TokenKind.Parameter:
                Advance();
                return new AqlParameter(token.Text, token.Position);
            case TokenKind.Identifier:
                throw Unsupported("coded-term name predicate", "Coded-term name predicates are not supported.", token.Position);
            default:
                throw Syntax($"Expected a name string or parameter after ',', found {token.Describe()}.", token.Position);
        }
    }

    private AqlPredicateComparison ParsePredicateComparison()
    {
        AqlPosition start = _current.Position;
        AqlPath path = ParsePath();
        AqlComparisonOperator comparisonOperator = ParseComparisonOperator()
            ?? throw Syntax($"Expected a comparison operator in predicate, found {_current.Describe()}.", _current.Position);
        return new AqlPredicateComparison(path, comparisonOperator, ParsePredicateValue(), start);
    }

    private AqlOperand ParsePredicateValue()
    {
        Token valueToken = _current;
        return ParseLiteralOrParameter()
            ?? throw (valueToken.Kind is TokenKind.Identifier or TokenKind.NodeId
                ? Unsupported("path or unquoted value in predicate", "Predicate values must be literals or parameters.", valueToken.Position)
                : Syntax($"Expected a literal or parameter in predicate, found {valueToken.Describe()}.", valueToken.Position));
    }

    private AqlOperand? ParseLiteralOrParameter()
    {
        Token token = _current;
        switch (token.Kind)
        {
            case TokenKind.String:
                Advance();
                return new AqlStringLiteral(token.Text, token.Position);
            case TokenKind.Number:
                // Validate before Advance: lexing the next token can throw and would mask this issue.
                AqlLiteral number = ParseNumber(token.Text, token.Position);
                Advance();
                return number;
            case TokenKind.Minus:
                Token digits = Peek();
                if (digits.Kind != TokenKind.Number)
                {
                    throw Syntax($"Expected a number after '-', found {digits.Describe()}.", digits.Position);
                }

                AqlLiteral negative = ParseNumber("-" + digits.Text, token.Position);
                Advance();
                Advance();
                return negative;
            case TokenKind.Parameter:
                Advance();
                return new AqlParameter(token.Text, token.Position);
            case TokenKind.Identifier when token.IsKeyword("TRUE") || token.IsKeyword("FALSE"):
                Advance();
                return new AqlBooleanLiteral(token.IsKeyword("TRUE"), token.Position);
            case TokenKind.Identifier when token.IsKeyword("NULL"):
                Advance();
                return new AqlNullLiteral(token.Position);
            default:
                return null;
        }
    }

    private AqlComparisonOperator? ParseComparisonOperator()
    {
        AqlComparisonOperator? comparisonOperator = _current.Kind switch
        {
            TokenKind.Equal => AqlComparisonOperator.Equal,
            TokenKind.NotEqual => AqlComparisonOperator.NotEqual,
            TokenKind.Less => AqlComparisonOperator.LessThan,
            TokenKind.LessOrEqual => AqlComparisonOperator.LessThanOrEqual,
            TokenKind.Greater => AqlComparisonOperator.GreaterThan,
            TokenKind.GreaterOrEqual => AqlComparisonOperator.GreaterThanOrEqual,
            _ => null,
        };
        if (comparisonOperator is not null)
        {
            Advance();
        }

        return comparisonOperator;
    }

    private bool IsFunctionCall() => _current.Kind == TokenKind.Identifier && Peek().Kind == TokenKind.LeftParen;

    private bool StartsLiteralOrParameter() =>
        _current.Kind is TokenKind.String or TokenKind.Number or TokenKind.Minus or TokenKind.Parameter
        || _current.IsKeyword("TRUE") || _current.IsKeyword("FALSE") || _current.IsKeyword("NULL");

    private void Enter(Token token) => CheckDepth(++_depth, token);

    private void Exit() => _depth--;

    private static void CheckDepth(int depth, Token token)
    {
        if (depth > AqlParser.MaxNestingDepth)
        {
            throw new ParseAbortedException(new AqlIssue(
                AqlIssueKind.LimitExceeded,
                $"Nesting exceeds the maximum depth of {AqlParser.MaxNestingDepth}.",
                token.Position));
        }
    }

    private void Advance()
    {
        _current = Read(_peeked ?? _lexer.NextToken());
        _peeked = null;
    }

    /// <summary>
    /// Looks one token ahead without failing on an <see cref="TokenKind.Invalid"/> token: the error is raised only
    /// if that token becomes current, so the construct before it (e.g. a URI in MATCHES) is classified first.
    /// </summary>
    private Token Peek() => _peeked ??= _lexer.NextToken();

    private bool Accept(TokenKind kind)
    {
        if (_current.Kind != kind)
        {
            return false;
        }

        Advance();
        return true;
    }

    private bool AcceptKeyword(string keyword)
    {
        if (!_current.IsKeyword(keyword))
        {
            return false;
        }

        Advance();
        return true;
    }

    private void Expect(TokenKind kind, string expected)
    {
        if (!Accept(kind))
        {
            throw Syntax($"Expected {expected}, found {_current.Describe()}.", _current.Position);
        }
    }

    private void ExpectKeyword(string keyword)
    {
        if (!AcceptKeyword(keyword))
        {
            throw Syntax($"Expected {keyword}, found {_current.Describe()}.", _current.Position);
        }
    }
}
