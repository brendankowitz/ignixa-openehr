// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Superpower;
using K = Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind>;

namespace Ignixa.OpenEhr.Aql.Parsing;

internal sealed partial class AqlGrammar
{
    private TokenListParser<K, AqlCondition> Condition(int depth) =>
        Logical(Unary(depth),
            items => new AqlAnd(items, items[0].Position),
            items => new AqlOr(items, items[0].Position));

    private TokenListParser<K, AqlCondition> Unary(int depth) => Decide<AqlCondition>(input =>
    {
        Lexeme start = Current(input);
        if (Is(start, "NOT"))
        {
            return Word("NOT").IgnoreThen(Unary(Nested(depth, start)))
                .Select(inner => (AqlCondition)new AqlNot(inner, At(start)));
        }

        if (Is(start, "EXISTS"))
        {
            return Word("EXISTS").IgnoreThen(IdentifiedPath())
                .Select(path => (AqlCondition)new AqlExists(path, At(start)));
        }

        if (start.Kind == K.LeftParen)
        {
            return Condition(Nested(depth, start)).Between(Kind(K.LeftParen), Expect(K.RightParen, "')'"));
        }

        if (IsValue(start))
        {
            throw Syntax($"Expected an identified path on the left of a condition, found {Describe(start)}.", start);
        }

        return Operand(depth).Then(left => Comparison(left, depth));
    });

    private TokenListParser<K, AqlCondition> Comparison(AqlOperand left, int depth) => Decide<AqlCondition>(input =>
    {
        Lexeme token = Current(input);
        if (Is(token, "LIKE") || Is(token, "MATCHES"))
        {
            if (left is not AqlIdentifiedPath path)
            {
                throw Unsupported("function with LIKE or MATCHES",
                    "LIKE and MATCHES take an identified path on the left, not a function.", left.Position);
            }

            return Is(token, "LIKE")
                ? Word("LIKE").IgnoreThen(Like(path))
                : Word("MATCHES").IgnoreThen(Matches(path, depth));
        }

        string expected = left is AqlFunctionCall
            ? "a comparison operator after a function"
            : "a comparison operator, LIKE, or MATCHES";
        return from op in ComparisonOperator(expected)
               from right in Operand(depth)
               select left is AqlIdentifiedPath identified && right is not AqlFunctionCall
                   ? (AqlCondition)new AqlComparison(identified, op, right, left.Position)
                   : new AqlFunctionComparison(left, op, right, left.Position);
    });

    private TokenListParser<K, AqlCondition> Like(AqlIdentifiedPath path) => Decide<AqlCondition>(input =>
    {
        Lexeme pattern = Current(input);
        ParseAbortedException InvalidPattern() =>
            Syntax($"LIKE takes a string or parameter pattern, found {Describe(pattern)}.", pattern);

        if (!IsValue(pattern))
        {
            throw InvalidPattern();
        }

        // Validate the literal first, even if its type cannot be a pattern.
        return Value().Select(value => value is AqlStringLiteral or AqlParameter
            ? (AqlCondition)new AqlLike(path, value, path.Position)
            : throw InvalidPattern());
    });

    private TokenListParser<K, AqlCondition> Matches(AqlIdentifiedPath path, int depth) => Decide<AqlCondition>(input =>
    {
        if (IsCall(input))
        {
            return Terminology(Current(input), depth)
                .Select(call => (AqlCondition)new AqlMatchesTerminology(path, [call], path.Position));
        }

        return Expect(K.LeftBrace, "'{' after MATCHES").IgnoreThen(MatchesBody(path, depth));
    });

    private TokenListParser<K, AqlCondition> MatchesBody(AqlIdentifiedPath path, int depth) => Decide<AqlCondition>(input =>
    {
        TokenListParser<K, Lexeme> close = Expect(K.RightBrace, "'}'");
        if (Current(input).Kind == K.Uri)
        {
            return from uri in Kind(K.Uri)
                   from endBrace in close
                   select (AqlCondition)new AqlMatchesUri(path, uri.ToStringValue(), path.Position);
        }

        return from first in MatchesItem(depth, first: true)
               from rest in Comma.IgnoreThen(MatchesItem(depth, first: false)).Many()
               from endBrace in close
               select first is AqlFunctionCall || rest.Any(item => item is AqlFunctionCall)
                   ? (AqlCondition)new AqlMatchesTerminology(path, [first, .. rest], path.Position)
                   : new AqlMatches(path, [first, .. rest], path.Position);
    });

    private TokenListParser<K, AqlOperand> MatchesItem(int depth, bool first) => Decide<AqlOperand>(input =>
    {
        Lexeme token = Current(input);
        if (IsCall(input))
        {
            return Terminology(token, depth).Select(call => (AqlOperand)call);
        }

        if (IsValue(token))
        {
            return Value();
        }

        string expected = first ? "a literal, parameter, URI, or TERMINOLOGY()" : "a literal, parameter, or TERMINOLOGY()";
        throw Syntax($"Expected {expected} in MATCHES, found {Describe(token)}.", token);
    });

    private TokenListParser<K, AqlFunctionCall> Terminology(Lexeme name, int depth) =>
        Is(name, "TERMINOLOGY") ? Function(depth) : throw UnsupportedFunction(name);
}
