// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>One valid instance of every concrete <see cref="AqlNode"/> type, keyed by its type.</summary>
internal static class AqlNodeSamples
{
    private static readonly AqlPosition At = new AqlPosition(1, 1);

    public static IReadOnlyDictionary<Type, AqlNode> All { get; } = Build();

    public static AqlPath Path(params string[] attributes) =>
        new AqlPath([.. attributes.Select(attribute => new AqlPathSegment(attribute, null, At))], At);

    public static AqlIdentifiedPath Identified(string variable, params string[] attributes) =>
        new AqlIdentifiedPath(variable, null, attributes.Length == 0 ? null : Path(attributes), At);

    private static Dictionary<Type, AqlNode> Build()
    {
        AqlClassExpression composition = new AqlClassExpression("COMPOSITION", "c", null, null, null, At);
        AqlClassExpression observation = new AqlClassExpression("OBSERVATION", "o", null, null, null, At);
        AqlColumn column = new AqlColumn(Identified("c", "a"), null, At);
        AqlExists exists = new AqlExists(Identified("c", "a"), At);
        AqlFunctionCall terminology = new AqlFunctionCall(
            AqlFunction.Terminology,
            [new AqlStringLiteral("a", At), new AqlStringLiteral("b", At), new AqlStringLiteral("c", At)],
            At);
        AqlNode[] nodes =
        [
            new AqlQuery(new AqlSelect(false, [column], At), composition, null, [], null, null, At),
            new AqlSelect(false, [column], At),
            new AqlTop(5, AqlTopDirection.Forward, At),
            column,
            composition,
            new AqlContainmentAnd([composition, observation], At),
            new AqlContainmentOr([composition, observation], At),
            new AqlEhrIdPredicate(Path("ehr_id", "value"), new AqlStringLiteral("x", At), At),
            new AqlAnd([exists, exists], At),
            new AqlOr([exists, exists], At),
            new AqlNot(exists, At),
            exists,
            new AqlComparison(Identified("c", "a"), AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At),
            new AqlFunctionComparison(new AqlFunctionCall(AqlFunction.Abs, [Identified("c", "a")], At), AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At),
            new AqlLike(Identified("c", "a"), new AqlStringLiteral("x*", At), At),
            new AqlMatches(Identified("c", "a"), [new AqlIntegerLiteral(1, At)], At),
            new AqlMatchesUri(Identified("c", "a"), "terminology://x", At),
            new AqlMatchesTerminology(Identified("c", "a"), [terminology], At),
            Identified("c", "a"),
            terminology,
            new AqlAggregate(AqlAggregateFunction.Count, Identified("c", "a"), false, At),
            new AqlNodeId("at0001", At),
            new AqlParameter("p", At),
            new AqlBooleanLiteral(true, At),
            new AqlIntegerLiteral(1, At),
            new AqlRealLiteral(1.5m, At),
            new AqlStringLiteral("x", At),
            new AqlNullLiteral(At),
            Path("a"),
            new AqlPathSegment("a", null, At),
            new AqlPredicate(null, null, [new AqlPredicateComparison(Path("a"), AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At)], At),
            new AqlPredicateComparison(Path("a"), AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At),
            new AqlOrderBy(Identified("c", "a"), AqlSortDirection.Ascending, At),
        ];
        return nodes.ToDictionary(node => node.GetType());
    }
}
