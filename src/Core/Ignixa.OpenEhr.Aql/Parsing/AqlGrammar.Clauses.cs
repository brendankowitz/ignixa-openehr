// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using Ignixa.OpenEhr.Aql.Ast;
using Superpower;
using K = Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind>;

namespace Ignixa.OpenEhr.Aql.Parsing;

internal sealed partial class AqlGrammar
{
    private TokenListParser<K, AqlSelect> Selection() =>
        from start in Required(Word("SELECT"), "SELECT")
        from distinct in Word("DISTINCT").OptionalOrDefault()
        from top in Top().AsNullable().OptionalOrDefault()
        from columns in Column().AtLeastOnceDelimitedBy(Comma)
        select new AqlSelect(distinct.HasValue, top, [.. columns], At(start));

    private TokenListParser<K, AqlTop> Top() =>
        from top in Word("TOP")
        from count in Count("TOP", 1)
        from direction in TopDirection()
        select new AqlTop(count, direction, At(top));

    private static TokenListParser<K, AqlTopDirection?> TopDirection() => Decide<AqlTopDirection?>(input =>
    {
        Lexeme token = Current(input);
        if (Is(token, "FORWARD") || Is(token, "BACKWARD"))
        {
            // Both directions are legal variable names when the following token continues a column.
            Lexeme next = Peek(input);
            if (next.Kind is not (K.Slash or K.LeftBracket or K.Comma) && !Is(next, "AS") && !Is(next, "FROM"))
            {
                return Kind(K.Identifier).Value((AqlTopDirection?)(Is(token, "FORWARD") ? AqlTopDirection.Forward : AqlTopDirection.Backward));
            }
        }

        return Constant<AqlTopDirection?>(null);
    });

    private TokenListParser<K, AqlColumn> Column()
    {
        TokenListParser<K, Lexeme> optionalAlias = Word("AS").IgnoreThen(Alias()).OptionalOrDefault();
        return Superpower.Parse.Sequence(ColumnExpression(), optionalAlias).Select(parts =>
        {
            (IAqlColumnExpression expression, Lexeme alias) = parts;
            return new AqlColumn(expression, alias.HasValue ? alias.ToStringValue() : null,
                expression.Position, alias.HasValue ? At(alias) : AqlPosition.None);
        });
    }

    private TokenListParser<K, Lexeme> Alias() => Decide<Lexeme>(input =>
    {
        Lexeme token = Current(input);
        return token.Kind == K.Identifier && AqlSyntax.IsVariableName(token.ToStringValue())
            ? Kind(K.Identifier)
            : throw Syntax($"Expected an alias after AS, found {Describe(token)}.", token);
    });

    private TokenListParser<K, IAqlColumnExpression> ColumnExpression()
    {
        var literal = _value.Select(value => (IAqlColumnExpression)value);
        var path = _identifiedPath.Select(value => (IAqlColumnExpression)value);
        var call = Function(0).Select(value => (IAqlColumnExpression)value);
        return Decide<IAqlColumnExpression>(input =>
        {
            Lexeme start = Current(input);
            if (IsCall(input))
            {
                AqlAggregateFunction? aggregate = start.ToStringValue().ToUpperInvariant() switch
                {
                    "COUNT" => AqlAggregateFunction.Count,
                    "SUM" => AqlAggregateFunction.Sum,
                    "AVG" => AqlAggregateFunction.Avg,
                    "MIN" => AqlAggregateFunction.Min,
                    "MAX" => AqlAggregateFunction.Max,
                    _ => null,
                };
                return aggregate is { } function
                    ? Aggregate(function).Select(a => (IAqlColumnExpression)a)
                    : call;
            }

            if (start.Kind == K.Parameter)
            {
                throw Unsupported("parameter column", "A parameter is not supported as a column; select a literal or path.", At(start));
            }

            return IsValue(start) ? literal : path;
        });
    }

    private TokenListParser<K, AqlAggregate> Aggregate(AqlAggregateFunction function) =>
        from name in Kind(K.Identifier)
        from open in Kind(K.LeftParen)
        from distinct in Word("DISTINCT").OptionalOrDefault()
        from argument in AggregateArgument(function, distinct)
        from close in Expect(K.RightParen, "')'")
        select new AqlAggregate(function, argument, distinct.HasValue, At(name));

    private TokenListParser<K, AqlIdentifiedPath?> AggregateArgument(AqlAggregateFunction function, Lexeme distinct)
    {
        if (distinct.HasValue && function != AqlAggregateFunction.Count)
        {
            throw Syntax("DISTINCT is only valid in COUNT.", distinct);
        }

        return Decide<AqlIdentifiedPath?>(input =>
        {
            Lexeme token = Current(input);
            if (token.Kind != K.Star)
            {
                return _identifiedPath.AsNullable();
            }

            return function == AqlAggregateFunction.Count && !distinct.HasValue
                ? Kind(K.Star).Value((AqlIdentifiedPath?)null)
                : throw Syntax("'*' is only valid as COUNT(*).", token);
        });
    }

    private TokenListParser<K, ImmutableArray<AqlOrderBy>> Ordering() =>
        Word("ORDER").IgnoreThen(Required(Word("BY"), "BY"))
            .IgnoreThen(OrderItem().AtLeastOnceDelimitedBy(Comma))
            .Select(items => items.ToImmutableArray()).OptionalOrDefault([]);

    private TokenListParser<K, AqlOrderBy> OrderItem()
    {
        var direction = Word("DESC").Or(Word("DESCENDING")).Value(AqlSortDirection.Descending)
            .Or(Word("ASC").Or(Word("ASCENDING")).Value(AqlSortDirection.Ascending))
            .OptionalOrDefault(AqlSortDirection.Ascending);
        return Superpower.Parse.Sequence(_identifiedPath, direction)
            .Select(parts => new AqlOrderBy(parts.Item1, parts.Item2, parts.Item1.Position));
    }

    private TokenListParser<K, (int? Limit, int? Offset)> Window(bool hasTop) => Decide<(int?, int?)>(input =>
    {
        Lexeme token = Current(input);
        if (Is(token, "OFFSET"))
        {
            throw Syntax("OFFSET requires a preceding LIMIT.", token);
        }

        if (!Is(token, "LIMIT"))
        {
            return Constant<(int?, int?)>((null, null));
        }

        if (hasTop)
        {
            throw Syntax("TOP cannot be combined with LIMIT; use one or the other.", token);
        }

        // AQL 1.1 §3.13.6.1 requires integer row counts >= 1 and integer offsets >= 0.
        return from limit in Word("LIMIT").IgnoreThen(Count("LIMIT", 1))
               from offset in Word("OFFSET").IgnoreThen(Count("OFFSET", 0)).Optional()
               select ((int?)limit, offset);
    });

    private TokenListParser<K, int> Count(string clause, int minimum) => Decide<int>(input =>
    {
        Lexeme token = Current(input);
        Lexeme digits = token.Kind == K.Minus ? Peek(input) : token;
        if (digits.Kind == K.Number
            && AqlNumberLiteral.HasExponent(digits.Span.Source.AsSpan(digits.Span.Position.Absolute, digits.Span.Length)))
        {
            throw Syntax($"{clause} takes an integer of at least {minimum}; scientific notation is not allowed.", token);
        }

        return token.Kind == K.Number
            && int.TryParse(token.ToStringValue(), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && value >= minimum
            ? Kind(K.Number).Value(value)
            : throw Syntax($"{clause} takes an integer of at least {minimum}, found {Describe(token)}.", token);
    });
}
