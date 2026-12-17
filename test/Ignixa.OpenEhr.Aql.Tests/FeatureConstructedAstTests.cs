// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.Aql.Ast.AqlFeature;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// <see cref="AqlQuery.Features"/> on trees built in code rather than parsed. Each expected set is written by hand
/// from the construct the tree holds, not derived from the scanner, and together the cases name every
/// <see cref="AqlFeature"/> so a new value cannot ship without a pinned meaning.
/// </summary>
public class FeatureConstructedAstTests
{
    private static readonly AqlPosition At = new AqlPosition(1, 1);

    private static readonly Dictionary<string, (Func<AqlQuery> Build, AqlFeature[] Expected)> Cases =
        new Dictionary<string, (Func<AqlQuery>, AqlFeature[])>
        {
            ["select-distinct-and-alias"] = (
                () => Query(Select(true, Column(Path("c", "a"), "n")), Composition()),
                [SelectDistinct, PathColumn, ColumnAlias]),
            ["aggregates"] = (
                () => Query(
                    Select(
                        false,
                        Column(new AqlAggregate(AqlAggregateFunction.Count, null, false, At)),
                        Column(new AqlAggregate(AqlAggregateFunction.Count, Path("c", "a"), false, At)),
                        Column(new AqlAggregate(AqlAggregateFunction.Count, Path("c", "a"), true, At)),
                        Column(new AqlAggregate(AqlAggregateFunction.Min, Path("c", "a"), false, At)),
                        Column(new AqlAggregate(AqlAggregateFunction.Max, Path("c", "a"), false, At)),
                        Column(new AqlAggregate(AqlAggregateFunction.Sum, Path("c", "a"), false, At)),
                        Column(new AqlAggregate(AqlAggregateFunction.Avg, Path("c", "a"), false, At))),
                    Composition()),
                [CountStar, CountPath, CountDistinct, Min, Max, Sum, Avg]),
            ["containment-tree"] = (
                () => Query(
                    Select(false, Column(Path("c", "a"))),
                    new AqlClassExpression(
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
                        At)),
                [PathColumn, ArchetypePredicate, Contains, ContainmentAnd, ContainmentOr]),
            ["ehr-id-path-and-predicate"] = (
                () => Query(
                    Select(false, Column(Path("e", "ehr_id", "value"))),
                    new AqlClassExpression("EHR", "e", null, EhrId("x"), new AqlClassExpression("COMPOSITION", "c", null, null, null, At), At)),
                [PathColumn, EhrIdPath, EhrIdPredicate, Contains]),
            ["ehr-metadata-path"] = (
                () => Query(Select(false, Column(Path("e", "time_created", "value"))), Ehr()),
                [PathColumn, EhrMetadataPath]),
            ["where-conditions-and-trailing-clauses"] = (
                () => new AqlQuery(
                    Select(false, Column(Path("c", "a"))),
                    Composition(),
                    new AqlAnd(
                        [
                            new AqlNot(new AqlExists(Path("c", "a"), At), At),
                            new AqlOr(
                                [
                                    new AqlComparison(Path("c", "b"), AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At),
                                    new AqlLike(Path("c", "c"), new AqlStringLiteral("x*", At), At),
                                ],
                                At),
                            new AqlMatches(Path("c", "d"), [new AqlIntegerLiteral(1, At), new AqlIntegerLiteral(2, At)], At),
                            new AqlComparison(Path("c", "e"), AqlComparisonOperator.Equal, Path("c", "f"), At),
                        ],
                        At),
                    [new AqlOrderBy(Path("c", "g"), AqlSortDirection.Ascending, At)],
                    10,
                    5,
                    At),
                [PathColumn, WhereAnd, WhereNot, Exists, WhereOr, Comparison, Like, MatchesValues, PathComparison, OrderBy, Limit, Offset]),
            ["function-and-literal-columns"] = (
                () => Query(
                    Select(
                        false,
                        Column(new AqlFunctionCall(AqlFunction.Length, [Path("c", "a")], At)),
                        Column(new AqlFunctionCall(AqlFunction.Abs, [Path("c", "a")], At)),
                        Column(new AqlFunctionCall(AqlFunction.Now, [], At)),
                        Column(Terminology()),
                        Column(new AqlIntegerLiteral(1, At)),
                        Column(new AqlNullLiteral(At))),
                    Composition()),
                [FunctionColumn, StringFunction, NumericFunction, TemporalFunction, TerminologyFunction, LiteralColumn, NullLiteral]),
            ["function-comparison"] = (
                () => new AqlQuery(
                    Select(false, Column(Path("c", "a"))),
                    Composition(),
                    new AqlFunctionComparison(new AqlFunctionCall(AqlFunction.Abs, [Path("c", "a")], At), AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At),
                    [],
                    null,
                    null,
                    At),
                [PathColumn, FunctionComparison, NumericFunction]),
            ["top"] = (
                () => Query(new AqlSelect(false, new AqlTop(5, AqlTopDirection.Forward, At), [Column(Path("c", "a"))], At), Composition()),
                [Top, PathColumn]),
            ["matches-uri"] = (
                () => Where(new AqlMatchesUri(Path("c", "a"), "terminology://x", At)),
                [PathColumn, MatchesUri]),
            ["matches-terminology"] = (
                () => Where(new AqlMatchesTerminology(Path("c", "a"), [Terminology()], At)),
                [PathColumn, MatchesTerminology, TerminologyFunction]),
            ["class-predicate"] = (
                () => Query(
                    Select(false, Column(Path("c", "a"))),
                    new AqlClassExpression("COMPOSITION", "c", null, null, UidPredicate(), null, null, At)),
                [PathColumn, ClassPredicate]),
            ["version-predicate"] = (
                () => Query(
                    Select(false, Column(Path("v", "a"))),
                    new AqlClassExpression("VERSION", "v", null, null, UidPredicate(), null, null, At)),
                [PathColumn, AqlFeature.Version, VersionPredicate]),
            ["versioned-object-and-latest-version"] = (
                () => Query(
                    Select(false, Column(Path("v", "a"))),
                    new AqlClassExpression(
                        "EHR",
                        "e",
                        null,
                        null,
                        new AqlClassExpression(
                            "VERSIONED_OBJECT",
                            "vo",
                            null,
                            null,
                            new AqlClassExpression("VERSION", "v", null, null, null, AqlVersionSelector.LatestVersion, null, At),
                            At),
                        At)),
                [PathColumn, Contains, VersionedObject, AqlFeature.Version, LatestVersion]),
            ["all-versions"] = (
                () => Query(
                    Select(false, Column(Path("v", "a"))),
                    new AqlClassExpression("VERSION", "v", null, null, null, AqlVersionSelector.AllVersions, null, At)),
                [PathColumn, AqlFeature.Version, AllVersions]),
        };

    public static TheoryData<string> CaseNames => new TheoryData<string>(Cases.Keys);

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void GivenConstructedQuery_WhenFeaturesRead_ThenTheyAreExactlyTheConstructsHeld(string name)
    {
        (Func<AqlQuery> build, AqlFeature[] expected) = Cases[name];

        build().Features.OrderBy(f => f).ShouldBe(expected.OrderBy(f => f));
    }

    [Fact]
    public void GivenConstructedCases_WhenCombined_ThenEveryFeatureIsPinnedByAtLeastOneCase()
    {
        HashSet<AqlFeature> pinned = Cases.Values.SelectMany(c => c.Expected).ToHashSet();

        Enum.GetValues<AqlFeature>().Where(feature => !pinned.Contains(feature)).ShouldBeEmpty();
    }

    [Fact]
    public void GivenQueryRebuiltWithOtherFrom_WhenFeaturesCompared_ThenOnlyTheFromFeaturesChange()
    {
        AqlQuery original = Query(Select(false, Column(Path("v", "a"))), new AqlClassExpression("VERSION", "v", null, null, null, At));

        // Read before WithFrom: once the original's cached set exists, a WithFrom that copied it would show up below.
        ImmutableHashSet<AqlFeature> originalFeatures = original.Features;
        AqlQuery rebuilt = original.WithFrom(
            new AqlClassExpression("EHR", "e", null, AqlEhrIdPredicate.Implicit(new AqlParameter("ehrId", At)), null, At));

        originalFeatures.OrderBy(f => f).ShouldBe(new[] { PathColumn, AqlFeature.Version }.OrderBy(f => f));
        rebuilt.Features.OrderBy(f => f).ShouldBe(new[] { PathColumn, EhrIdPredicate }.OrderBy(f => f));
        originalFeatures.Except(rebuilt.Features).ShouldBe([AqlFeature.Version]);
        rebuilt.Features.Except(originalFeatures).ShouldBe([EhrIdPredicate]);
        original.Features.ShouldBeSameAs(originalFeatures);
    }

    private static AqlQuery Where(AqlCondition condition) =>
        new AqlQuery(Select(false, Column(Path("c", "a"))), Composition(), condition, [], null, null, At);

    private static AqlQuery Query(AqlSelect select, AqlClassExpression from) => new AqlQuery(select, from, null, [], null, null, At);

    private static AqlSelect Select(bool distinct, params AqlColumn[] columns) => new AqlSelect(distinct, [.. columns], At);

    private static AqlColumn Column(IAqlColumnExpression expression, string? alias = null) => new AqlColumn(expression, alias, At);

    private static AqlIdentifiedPath Path(string variable, params string[] attributes) =>
        new AqlIdentifiedPath(variable, null, new AqlPath([.. attributes.Select(a => new AqlPathSegment(a, null, At))], At), At);

    private static AqlClassExpression Composition() => new AqlClassExpression("COMPOSITION", "c", null, null, null, At);

    private static AqlClassExpression Ehr() => new AqlClassExpression("EHR", "e", null, null, null, At);

    private static AqlEhrIdPredicate EhrId(string value) =>
        new AqlEhrIdPredicate(new AqlPath([new AqlPathSegment("ehr_id", null, At), new AqlPathSegment("value", null, At)], At), new AqlStringLiteral(value, At), At);

    private static AqlPredicate UidPredicate() => new AqlPredicate(
        null,
        null,
        [new AqlPredicateComparison(new AqlPath([new AqlPathSegment("uid", null, At), new AqlPathSegment("value", null, At)], At), AqlComparisonOperator.Equal, new AqlParameter("u", At), At)],
        At);

    private static AqlFunctionCall Terminology() =>
        new AqlFunctionCall(AqlFunction.Terminology, [new AqlStringLiteral("a", At), new AqlStringLiteral("b", At), new AqlStringLiteral("c", At)], At);
}
