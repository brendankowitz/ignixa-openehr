// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;
using Superpower;
using Superpower.Model;
using K = Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind>;

namespace Ignixa.OpenEhr.Aql.Parsing;

internal sealed partial class AqlGrammar
{
    private TokenListParser<K, AqlIdentifiedPath> IdentifiedPath() =>
        from variable in PathVariable()
        from predicate in OptionalPredicate(0)
        from path in Slash.IgnoreThen(Path(0)).AsNullable().OptionalOrDefault()
        select new AqlIdentifiedPath(variable.ToStringValue(), predicate, path, At(variable));

    private TokenListParser<K, Lexeme> PathVariable() => Decide<Lexeme>(input =>
    {
        Lexeme token = Current(input);
        if (IsCall(input))
        {
            throw UnsupportedFunction(token);
        }

        return token.Kind == K.Identifier && AqlSyntax.IsVariableName(token.ToStringValue())
            ? Kind(K.Identifier)
            : throw Syntax($"Expected a variable or identified path, found {Describe(token)}.", token);
    });

    private TokenListParser<K, AqlPath> Path(int depth) =>
        Segment(depth).AtLeastOnceDelimitedBy(Slash).Select(parts => new AqlPath([.. parts], parts[0].Position));

    private TokenListParser<K, AqlPathSegment> Segment(int depth) =>
        from attribute in Expect(K.Identifier, "an attribute name in path")
        from predicate in OptionalPredicate(depth)
        select new AqlPathSegment(attribute.ToStringValue(), predicate, At(attribute));

    private TokenListParser<K, AqlPredicate?> OptionalPredicate(int depth) => Decide<AqlPredicate?>(input =>
    {
        Lexeme open = Current(input);
        if (open.Kind != K.LeftBracket)
        {
            return Constant<AqlPredicate?>(null);
        }

        return Kind(K.LeftBracket).IgnoreThen(PredicateBody(open, Nested(depth, open))).AsNullable();
    });

    // Reduce each conjunct immediately: a second node constraint must fail before a later bad conjunct.
    // The shorthand (including its optional name) can only appear at the head.
    private TokenListParser<K, AqlPredicate> PredicateBody(Lexeme open, int depth) => input =>
    {
        AqlOperand? nodeId = null;
        AqlOperand? name = null;
        var comparisons = ImmutableArray.CreateBuilder<AqlPredicateComparison>();
        TokenList<K> remaining = input;
        bool constrained = false;
        TokenListParser<K, Lexeme> and = Word("AND");
        TokenListParser<K, (AqlNodeId? Id, AqlPredicateComparison? Comparison)> conjunct = PredicateComparison(depth);
        while (true)
        {
            if (remaining == input && !StartsComparison(remaining))
            {
                var shorthand = Shorthand()(remaining);
                (nodeId, name) = shorthand.Value;
                remaining = shorthand.Remainder;
                constrained = true;
            }
            else
            {
                var part = conjunct(remaining);
                remaining = part.Remainder;
                (AqlNodeId? id, AqlPredicateComparison? comparison) = part.Value;
                AqlOperand? constraint = id ?? (comparison is { ConstrainsArchetypeNodeId: true } ? comparison.Value : null);
                if (constraint is not null && constrained)
                {
                    throw Unsupported("multiple archetype node ids in predicate",
                        "A predicate may constrain the archetype node id only once.", constraint.Position);
                }

                constrained |= constraint is not null;
                nodeId ??= id;
                if (comparison is not null)
                {
                    comparisons.Add(comparison);
                }
            }

            var separator = and(remaining);
            if (!separator.HasValue)
            {
                break;
            }

            remaining = separator.Remainder;
        }

        if (Is(Current(remaining), "OR"))
        {
            throw Unsupported("OR in predicate", "OR is not supported inside a predicate.", At(Current(remaining)));
        }

        var close = Expect(K.RightBracket, "']'")(remaining);
        var predicate = new AqlPredicate(nodeId, name, comparisons.ToImmutable(), At(open));
        return TokenListParserResult.Value(predicate, input, close.Remainder);
    };

    private static bool StartsComparison(TokenList<K> input)
    {
        if (Current(input).Kind != K.Identifier)
        {
            return false;
        }

        K next = Peek(input).Kind;
        return next is K.LeftBracket or K.Slash || Operator(next) is not null;
    }

    private TokenListParser<K, (AqlOperand Id, AqlOperand? Name)> Shorthand() =>
        from id in NodeIdOrParameter()
        from name in Comma.IgnoreThen(PredicateName()).AsNullable().OptionalOrDefault()
        select (id, name);

    private static bool IsNodeId(Lexeme token) =>
        token.Kind is K.Identifier or K.NodeId && (AqlSyntax.IsAtCode(token.ToStringValue()) || AqlSyntax.IsArchetypeId(token.ToStringValue()));

    private TokenListParser<K, AqlOperand> NodeIdOrParameter() => Decide<AqlOperand>(input =>
    {
        Lexeme token = Current(input);
        if (token.Kind == K.Parameter)
        {
            return Value();
        }

        return IsNodeId(token)
            ? Kind(token.Kind).Value((AqlOperand)new AqlNodeId(token.ToStringValue(), At(token)))
            : throw Syntax($"Expected an archetype node id, archetype id, parameter, or path in predicate, found {Describe(token)}.", token);
    });

    private TokenListParser<K, AqlOperand> PredicateName() => Decide<AqlOperand>(input =>
    {
        Lexeme token = Current(input);
        return token.Kind switch
        {
            K.String or K.Parameter => Value(),
            K.Identifier => throw Unsupported("coded-term name predicate", "Coded-term name predicates are not supported.", At(token)),
            _ => throw Syntax($"Expected a name string or parameter after ',', found {Describe(token)}.", token),
        };
    });

    private TokenListParser<K, (AqlNodeId? Id, AqlPredicateComparison? Comparison)> PredicateComparison(int depth) =>
        from path in Path(depth)
        from op in ComparisonOperator("a comparison operator in predicate")
        from value in PredicateValue(op == AqlComparisonOperator.Equal && path.IsPlainPath("archetype_node_id"))
        select value is AqlNodeId id
            ? ((AqlNodeId?)id, (AqlPredicateComparison?)null)
            : (null, new AqlPredicateComparison(path, op, value, path.Position));

    private TokenListParser<K, AqlOperand> PredicateValue(bool allowNodeId) => Decide<AqlOperand>(input =>
    {
        Lexeme token = Current(input);
        if (allowNodeId && IsNodeId(token))
        {
            return NodeIdOrParameter();
        }

        if (IsValue(token))
        {
            return Value();
        }

        throw token.Kind is K.Identifier or K.NodeId
            ? Unsupported("path or unquoted value in predicate", "Predicate values must be literals or parameters.", At(token))
            : Syntax($"Expected a literal or parameter in predicate, found {Describe(token)}.", token);
    });
}
