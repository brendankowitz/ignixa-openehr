// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Superpower;
using Filter = (Ignixa.OpenEhr.Aql.Ast.AqlOperand? Archetype, Ignixa.OpenEhr.Aql.Ast.AqlEhrIdPredicate? EhrId,
    Ignixa.OpenEhr.Aql.Ast.AqlPredicate? Standard, Ignixa.OpenEhr.Aql.Ast.AqlVersionSelector? Version);
using K = Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind>;

namespace Ignixa.OpenEhr.Aql.Parsing;

internal sealed partial class AqlGrammar
{
    private static AqlClassExpression SingleRoot(AqlContainment root) =>
        root as AqlClassExpression ?? throw Unsupported("multiple FROM roots",
            "FROM has a single root class; combine classes beneath it with CONTAINS.", root.Position);

    private TokenListParser<K, AqlContainment> Containment(int depth) =>
        Logical(ContainmentTerm(depth),
            items => new AqlContainmentAnd(items, items[0].Position),
            items => new AqlContainmentOr(items, items[0].Position));

    private TokenListParser<K, AqlContainment> ContainmentTerm(int depth) => Decide<AqlContainment>(input =>
    {
        Lexeme start = Current(input);
        if (start.Kind == K.LeftParen)
        {
            return Containment(Nested(depth, start)).Between(Kind(K.LeftParen), Expect(K.RightParen, "')'"));
        }

        if (!IsClassName(start))
        {
            throw Syntax($"Expected an RM class name, found {Describe(start)}.", start);
        }

        return from type in Kind(K.Identifier)
               from variable in ClassVariable()
               from filter in ClassFilter(type)
               from children in Children(depth)
               select (AqlContainment)new AqlClassExpression(type.ToStringValue(), variable, filter.Archetype,
                   filter.EhrId, filter.Standard, filter.Version, children, At(type));
    });

    private static bool IsClassName(Lexeme token) =>
        token.Kind == K.Identifier && !AqlSyntax.ReservedWords.Contains(token.ToStringValue());

    private TokenListParser<K, string?> ClassVariable() => Decide<string?>(input =>
    {
        Lexeme token = Current(input);
        if (!IsClassName(token))
        {
            return Constant<string?>(null);
        }

        string name = token.ToStringValue();
        return AqlSyntax.IsVariableName(name)
            ? Kind(K.Identifier).Value((string?)name)
            : throw Syntax($"'{name}' is not a valid variable name.", token);
    });

    private TokenListParser<K, AqlContainment?> Children(int depth) => Decide<AqlContainment?>(input =>
    {
        Lexeme token = Current(input);
        if (Is(token, "NOT") && Is(Peek(input), "CONTAINS"))
        {
            throw Unsupported("NOT CONTAINS", "NOT CONTAINS is not supported.", At(token));
        }

        // CONTAINS owns the entire following disjunction, not just its first class.
        return Is(token, "CONTAINS")
            ? Word("CONTAINS").IgnoreThen(Containment(Nested(depth, token))).AsNullable()
            : Constant<AqlContainment?>(null);
    });

    private TokenListParser<K, Filter> ClassFilter(Lexeme type) =>
        Kind(K.LeftBracket).Then(open => Decide<Filter>(input =>
        {
            Lexeme token = Current(input);
            if ((Is(token, "LATEST_VERSION") || Is(token, "ALL_VERSIONS")) && Peek(input).Kind == K.RightBracket)
            {
                if (!Is(type, "VERSION"))
                {
                    throw Unsupported("class predicate other than archetype id",
                        $"{token.ToStringValue().ToUpperInvariant()} applies only to VERSION.", At(open));
                }

                AqlVersionSelector selector = Is(token, "LATEST_VERSION") ? AqlVersionSelector.LatestVersion : AqlVersionSelector.AllVersions;
                Filter filter = (null, null, null, selector);
                return Kind(K.Identifier).IgnoreThen(Kind(K.RightBracket)).Value(filter);
            }

            return PredicateBody(open, 1).Select(predicate => Classify(type, predicate));
        })).OptionalOrDefault();

    private static Filter Classify(Lexeme type, AqlPredicate predicate)
    {
        if (Is(type, "EHR"))
        {
            if (predicate is { ArchetypeNodeId: null, Comparisons: [{ Operator: AqlComparisonOperator.Equal } id] }
                && id.Path.IsPlainPath("ehr_id", "value") && id.Value is AqlStringLiteral or AqlParameter)
            {
                return (null, new AqlEhrIdPredicate(id.Path, id.Value, predicate.Position), null, null);
            }

            throw Unsupported("EHR predicate other than ehr_id/value",
                "EHR supports only the predicate [ehr_id/value = 'id' | $parameter].", predicate.Position);
        }

        if (AqlClassExpression.IsStandardPredicate(predicate))
        {
            return (null, null, predicate, null);
        }

        if (Is(type, "VERSION"))
        {
            throw Unsupported("VERSION archetype predicate",
                "VERSION takes LATEST_VERSION, ALL_VERSIONS, or a predicate on its own attributes, not an archetype id.", predicate.Position);
        }

        if (predicate is { NameValue: null, Comparisons.IsEmpty: true, ArchetypeNodeId: AqlParameter or AqlNodeId { IsArchetypeId: true } })
        {
            return (predicate.ArchetypeNodeId, null, null, null);
        }

        if (predicate is { ArchetypeNodeId: null, Comparisons: [{ Operator: AqlComparisonOperator.Equal } comparison] }
            && comparison.Path.IsPlainPath("archetype_node_id"))
        {
            if (comparison.Value is AqlParameter parameter)
            {
                return (parameter, null, null, null);
            }

            if (comparison.Value is AqlStringLiteral literal && AqlSyntax.IsArchetypeId(literal.Value))
            {
                return (new AqlNodeId(literal.Value, literal.Position), null, null, null);
            }
        }

        throw Unsupported("class predicate other than archetype id",
            "A FROM class supports only an archetype id or parameter predicate.", predicate.Position);
    }
}
