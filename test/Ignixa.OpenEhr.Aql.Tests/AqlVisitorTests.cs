// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// The typed visitor contract: every concrete node dispatches to its own method, the default walk visits each child in
/// a stable (rendering) order with the caller's context, and it copes with the deepest tree the parser accepts.
/// </summary>
public class AqlVisitorTests
{
    private static readonly AqlPosition At = new AqlPosition(1, 1);

    private static readonly Dictionary<string, (Func<AqlNode> Build, string[] Expected)> Traversals =
        new Dictionary<string, (Func<AqlNode>, string[])>
        {
            ["query"] = (
                () => new AqlQuery(
                    new AqlSelect(
                        false,
                        new AqlTop(5, null, At),
                        [
                            new AqlColumn(AqlNodeSamples.Identified("c", "a"), null, At),
                            new AqlColumn(new AqlAggregate(AqlAggregateFunction.Count, AqlNodeSamples.Identified("c", "b"), false, At), null, At),
                        ],
                        At),
                    new AqlClassExpression("COMPOSITION", "c", null, null, null, At),
                    new AqlExists(AqlNodeSamples.Identified("c", "d"), At),
                    [new AqlOrderBy(AqlNodeSamples.Identified("c", "e"), AqlSortDirection.Ascending, At)],
                    null,
                    null,
                    At),
                [
                    nameof(AqlQuery),
                    nameof(AqlSelect),
                    nameof(AqlTop),
                    nameof(AqlColumn), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment),
                    nameof(AqlColumn), nameof(AqlAggregate), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment),
                    nameof(AqlClassExpression),
                    nameof(AqlExists), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment),
                    nameof(AqlOrderBy), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment),
                ]),
            ["containment"] = (
                () => new AqlClassExpression(
                    "COMPOSITION",
                    "c",
                    new AqlNodeId("openEHR-EHR-COMPOSITION.encounter.v1", At),
                    null,
                    new AqlContainmentAnd(
                        [
                            new AqlClassExpression("OBSERVATION", "o", null, null, null, At),
                            new AqlContainmentOr(
                                [
                                    new AqlClassExpression("EVALUATION", "v", null, null, null, At),
                                    new AqlClassExpression("ACTION", "a", null, null, null, At),
                                ],
                                At),
                        ],
                        At),
                    At),
                [
                    nameof(AqlClassExpression), nameof(AqlNodeId),
                    nameof(AqlContainmentAnd), nameof(AqlClassExpression),
                    nameof(AqlContainmentOr), nameof(AqlClassExpression), nameof(AqlClassExpression),
                ]),
            ["ehr-id-predicate"] = (
                () => new AqlClassExpression(
                    "EHR",
                    "e",
                    null,
                    new AqlEhrIdPredicate(AqlNodeSamples.Path("ehr_id", "value"), new AqlStringLiteral("x", At), At),
                    new AqlClassExpression("COMPOSITION", "c", null, null, null, At),
                    At),
                [
                    nameof(AqlClassExpression),
                    nameof(AqlEhrIdPredicate), nameof(AqlPath), nameof(AqlPathSegment), nameof(AqlPathSegment), nameof(AqlStringLiteral),
                    nameof(AqlClassExpression),
                ]),
            ["class-standard-predicate"] = (
                () => new AqlClassExpression(
                    "COMPOSITION",
                    "c",
                    null,
                    null,
                    new AqlPredicate(null, null, [new AqlPredicateComparison(AqlNodeSamples.Path("uid", "value"), AqlComparisonOperator.Equal, new AqlParameter("u", At), At)], At),
                    null,
                    null,
                    At),
                [
                    nameof(AqlClassExpression),
                    nameof(AqlPredicate), nameof(AqlPredicateComparison), nameof(AqlPath), nameof(AqlPathSegment), nameof(AqlPathSegment), nameof(AqlParameter),
                ]),
            ["conditions"] = (
                () => new AqlAnd(
                    [
                        new AqlNot(new AqlComparison(AqlNodeSamples.Identified("c", "a"), AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At), At),
                        new AqlOr(
                            [
                                new AqlLike(AqlNodeSamples.Identified("c", "b"), new AqlStringLiteral("x*", At), At),
                                new AqlFunctionComparison(
                                    new AqlFunctionCall(AqlFunction.Abs, [AqlNodeSamples.Identified("c", "c")], At),
                                    AqlComparisonOperator.Equal,
                                    new AqlRealLiteral(1.5m, At),
                                    At),
                            ],
                            At),
                    ],
                    At),
                [
                    nameof(AqlAnd),
                    nameof(AqlNot), nameof(AqlComparison), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment), nameof(AqlIntegerLiteral),
                    nameof(AqlOr),
                    nameof(AqlLike), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment), nameof(AqlStringLiteral),
                    nameof(AqlFunctionComparison), nameof(AqlFunctionCall), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment), nameof(AqlRealLiteral),
                ]),
            ["matches"] = (
                () => new AqlAnd(
                    [
                        new AqlMatches(AqlNodeSamples.Identified("c", "a"), [new AqlBooleanLiteral(true, At), new AqlNullLiteral(At)], At),
                        new AqlMatchesUri(AqlNodeSamples.Identified("c", "b"), "terminology://x", At),
                        new AqlMatchesTerminology(
                            AqlNodeSamples.Identified("c", "c"),
                            [new AqlFunctionCall(AqlFunction.Terminology, [new AqlStringLiteral("a", At), new AqlStringLiteral("b", At), new AqlParameter("p", At)], At)],
                            At),
                    ],
                    At),
                [
                    nameof(AqlAnd),
                    nameof(AqlMatches), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment), nameof(AqlBooleanLiteral), nameof(AqlNullLiteral),
                    nameof(AqlMatchesUri), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment),
                    nameof(AqlMatchesTerminology), nameof(AqlIdentifiedPath), nameof(AqlPath), nameof(AqlPathSegment),
                    nameof(AqlFunctionCall), nameof(AqlStringLiteral), nameof(AqlStringLiteral), nameof(AqlParameter),
                ]),
            ["path-predicates"] = (
                () => new AqlIdentifiedPath(
                    "c",
                    new AqlPredicate(
                        new AqlNodeId("at0001", At),
                        new AqlStringLiteral("n", At),
                        [new AqlPredicateComparison(AqlNodeSamples.Path("a"), AqlComparisonOperator.Equal, new AqlParameter("p", At), At)],
                        At),
                    new AqlPath(
                        [
                            new AqlPathSegment(
                                "b",
                                new AqlPredicate(null, null, [new AqlPredicateComparison(AqlNodeSamples.Path("x"), AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At)], At),
                                At),
                        ],
                        At),
                    At),
                [
                    nameof(AqlIdentifiedPath),
                    nameof(AqlPredicate), nameof(AqlNodeId), nameof(AqlStringLiteral),
                    nameof(AqlPredicateComparison), nameof(AqlPath), nameof(AqlPathSegment), nameof(AqlParameter),
                    nameof(AqlPath), nameof(AqlPathSegment),
                    nameof(AqlPredicate), nameof(AqlPredicateComparison), nameof(AqlPath), nameof(AqlPathSegment), nameof(AqlIntegerLiteral),
                ]),
        };

    public static TheoryData<string> NodeTypeNames => new TheoryData<string>(ConcreteNodeTypes().Select(type => type.Name));

    public static TheoryData<string> TraversalNames => new TheoryData<string>(Traversals.Keys);

    [Fact]
    public void GivenNodeSamples_WhenCompared_ThenTheyNameEveryConcreteNodeType()
    {
        AqlNodeSamples.All.Keys.Select(type => type.Name).Order().ShouldBe(ConcreteNodeTypes().Select(type => type.Name).Order());
    }

    [Fact]
    public void GivenVisitorInterface_WhenInspected_ThenItHasOneVisitMethodPerConcreteNodeType()
    {
        string[] expected = [.. ConcreteNodeTypes().Select(type => "Visit" + type.Name["Aql".Length..]).Order()];

        string[] actual = [.. typeof(IAqlExpressionVisitor<,>).GetMethods().Select(method => method.Name).Order()];

        actual.ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(NodeTypeNames))]
    public void GivenAnyConcreteNode_WhenAccepted_ThenItsOwnTypedMethodReceivesItAndTheContext(string typeName)
    {
        AqlNode node = AqlNodeSamples.All.Single(pair => pair.Key.Name == typeName).Value;
        RecordingAqlVisitor visitor = new RecordingAqlVisitor();

        string output = node.Accept(visitor, "the-context");

        output.ShouldBe("Visit" + typeName["Aql".Length..]);
        visitor.Node.ShouldBeSameAs(node);
        visitor.Context.ShouldBe("the-context");
    }

    [Theory]
    [MemberData(nameof(TraversalNames))]
    public void GivenDefaultVisitor_WhenAccepted_ThenEveryChildIsVisitedInRenderingOrder(string name)
    {
        (Func<AqlNode> build, string[] expected) = Traversals[name];
        TracingAqlVisitor visitor = new TracingAqlVisitor();

        object? output = build().Accept(visitor, new object());

        visitor.Visited.ShouldBe(expected);
        output.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(TraversalNames))]
    public void GivenDefaultVisitor_WhenAccepted_ThenTheCallersContextReachesEveryNodeUnchanged(string name)
    {
        object context = new object();
        TracingAqlVisitor visitor = new TracingAqlVisitor();

        Traversals[name].Build().Accept(visitor, context);

        visitor.Contexts.ShouldNotBeEmpty();
        visitor.Contexts.ShouldAllBe(seen => ReferenceEquals(seen, context));
    }

    [Fact]
    public void GivenDefaultVisitorReused_WhenTwoTreesAreAccepted_ThenEachWalkSeesItsOwnContext()
    {
        object first = new object();
        object second = new object();
        TracingAqlVisitor visitor = new TracingAqlVisitor();

        Traversals["conditions"].Build().Accept(visitor, first);
        int firstCount = visitor.Contexts.Count;
        Traversals["matches"].Build().Accept(visitor, second);

        visitor.Contexts.Take(firstCount).ShouldAllBe(seen => ReferenceEquals(seen, first));
        visitor.Contexts.Skip(firstCount).ShouldAllBe(seen => ReferenceEquals(seen, second));
    }

    /// <summary>
    /// The default walk recurses, one stack frame set per level. The parser bounds nesting, so every parsed query is
    /// shallow enough; this builds the worst parsed shape (all three bounded nestings at their maximum in one query)
    /// and walks it. A tree built in code can be deeper and is not covered by this guarantee.
    /// </summary>
    [Fact]
    public void GivenQueryParsedAtEveryNestingLimit_WhenDefaultVisitorWalksIt_ThenEveryLevelIsVisited()
    {
        const int Depth = AqlParser.MaxNestingDepth;
        StringBuilder text = new StringBuilder("SELECT c FROM COMPOSITION c");
        for (int i = 0; i < Depth; i++)
        {
            text.Append(" CONTAINS SECTION s").Append(i).Append("[openEHR-EHR-SECTION.adhoc.v1]");
        }

        text.Append(" WHERE ")
            .Append(string.Concat(Enumerable.Repeat("NOT ", Depth)))
            .Append("c/a")
            .Append(string.Concat(Enumerable.Repeat("[x/a", Depth)))
            .Append(string.Concat(Enumerable.Repeat("=1]", Depth)))
            .Append(" = 1");
        AqlQuery query = Aql.Parse(text.ToString());
        TracingAqlVisitor visitor = new TracingAqlVisitor();

        query.Accept(visitor, new object());

        visitor.Visited.Count(type => type == nameof(AqlClassExpression)).ShouldBe(Depth + 1);
        visitor.Visited.Count(type => type == nameof(AqlNot)).ShouldBe(Depth);
        visitor.Visited.Count(type => type == nameof(AqlPredicate)).ShouldBe(Depth);

        // Deepest chain: Query, 32 NOT, Comparison, IdentifiedPath, Path, PathSegment, then Predicate, PredicateComparison,
        // Path, PathSegment for each of the 32 predicate levels, ending on the innermost path's last segment.
        visitor.MaxDepth.ShouldBe(1 + Depth + 4 + (4 * Depth));
    }

    private static IEnumerable<Type> ConcreteNodeTypes() =>
        typeof(AqlNode).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(AqlNode)) && !type.IsAbstract);
}
