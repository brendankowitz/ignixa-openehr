// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.Aql.Ast.AqlFeature;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// <see cref="AqlQuery.Features"/> reports exactly the constructs a query uses, so a translator can allow-list what
/// it executes. Each case pins the whole set: an extra feature is as wrong as a missing one.
/// </summary>
public class FeatureTests
{
    private const int DeepNesting = 100_000;
    private const int SharedDepth = 64;
    private static readonly AqlPosition At = new AqlPosition(1, 1);

    public static TheoryData<string, AqlFeature[]> Cases => new TheoryData<string, AqlFeature[]>
    {
        { "SELECT c FROM COMPOSITION c", [PathColumn] },
        {
            "SELECT DISTINCT c/name/value AS n FROM COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1] CONTAINS (OBSERVATION o AND (EVALUATION v OR ACTION a))",
            [SelectDistinct, PathColumn, ColumnAlias, ArchetypePredicate, Contains, ContainmentAnd, ContainmentOr]
        },
        {
            "SELECT e/ehr_id/value, COUNT(*), COUNT(e), COUNT(DISTINCT c/uid/value), MIN(c/a), MAX(c/a) FROM EHR e[ehr_id/value=$ehrId] CONTAINS COMPOSITION c",
            [PathColumn, EhrIdPath, CountStar, CountPath, CountDistinct, Min, Max, EhrIdPredicate, Contains]
        },
        {
            "SELECT c FROM COMPOSITION c WHERE NOT EXISTS c/a AND (c/b = 1 OR c/c LIKE 'x*') AND c/d MATCHES {1, 2} AND c/e > c/f ORDER BY c/g LIMIT 10 OFFSET 5",
            [PathColumn, WhereNot, Exists, WhereAnd, WhereOr, Comparison, Like, MatchesValues, PathComparison, OrderBy, Limit, Offset]
        },
        { "SELECT SUM(o/v), AVG(o/v) FROM OBSERVATION o", [Sum, Avg] },
        {
            "SELECT LENGTH(c/a), ABS(o/v), NOW(), TERMINOLOGY('a', 'b', 'c') FROM COMPOSITION c CONTAINS OBSERVATION o",
            [FunctionColumn, StringFunction, NumericFunction, TemporalFunction, TerminologyFunction, Contains]
        },
        { "SELECT CONCAT_WS('-', SUBSTRING(c/a, 1), ROUND(c/b, 2)) FROM COMPOSITION c", [FunctionColumn, StringFunction, NumericFunction] },
        { "SELECT c FROM COMPOSITION c WHERE LENGTH(c/a) > 1", [PathColumn, FunctionComparison, StringFunction] },
        { "SELECT c FROM COMPOSITION c WHERE c/a > CURRENT_DATE()", [PathColumn, FunctionComparison, TemporalFunction] },
        { "SELECT 1, NULL AS n FROM COMPOSITION c", [LiteralColumn, NullLiteral, ColumnAlias] },
        { "SELECT 'x' FROM COMPOSITION c", [LiteralColumn] },
        { "SELECT TOP 5 FORWARD c FROM COMPOSITION c", [Top, PathColumn] },
        {
            "SELECT c FROM COMPOSITION c WHERE c/a MATCHES {terminology://x} OR c/b MATCHES {TERMINOLOGY('a', 'b', 'c')}",
            [PathColumn, WhereOr, MatchesUri, MatchesTerminology, TerminologyFunction]
        },
        { "SELECT c FROM COMPOSITION c[uid/value=$u]", [PathColumn, ClassPredicate] },
        {
            "SELECT v FROM EHR e CONTAINS VERSIONED_OBJECT vo CONTAINS VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c",
            [PathColumn, Contains, VersionedObject, AqlFeature.Version, LatestVersion]
        },
        { "SELECT v FROM VERSION v[ALL_VERSIONS]", [PathColumn, AqlFeature.Version, AllVersions] },
        { "SELECT v FROM VERSION v[commit_audit/time_committed/value > '2020']", [PathColumn, AqlFeature.Version, VersionPredicate] },
        { "SELECT e/time_created/value FROM EHR e", [PathColumn, EhrMetadataPath] },
        { "SELECT e FROM EHR e", [PathColumn, EhrMetadataPath] },
        { "SELECT e/ehr_id FROM EHR e", [PathColumn, EhrMetadataPath] },
        { "SELECT E/ehr_id/value FROM EHR e", [PathColumn, EhrIdPath] },
        { "SELECT COUNT(DISTINCT e) FROM EHR e", [CountDistinct] },
        { "SELECT MAX(e/time_created/value) FROM EHR e", [Max, EhrMetadataPath] },
        {
            "SELECT c FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = 'x' ORDER BY e/time_created",
            [PathColumn, Contains, Comparison, EhrIdPath, OrderBy, EhrMetadataPath]
        },
        {
            "SELECT c/uid/value, c/context/start_time/value FROM EHR e CONTAINS COMPOSITION c WHERE EXISTS e/ehr_status",
            [PathColumn, Contains, Exists, EhrMetadataPath]
        },
        { "SELECT c FROM EHR e CONTAINS COMPOSITION c WHERE e/system_id/value LIKE 'x*'", [PathColumn, Contains, Like, EhrMetadataPath] },
        { "SELECT c FROM EHR e CONTAINS COMPOSITION c WHERE c/a = e/ehr_id/value", [PathColumn, Contains, PathComparison, EhrIdPath] },
        {
            "SELECT LENGTH(e/ehr_id/value) FROM EHR e WHERE ABS(e/x) > 1",
            [FunctionColumn, StringFunction, EhrIdPath, FunctionComparison, NumericFunction, EhrMetadataPath]
        },
        { "SELECT o/items[name/value=NULL]/value FROM OBSERVATION o", [PathColumn, NullLiteral] },
        { "SELECT c FROM COMPOSITION c WHERE c/a != NULL", [PathColumn, Comparison, NullLiteral] },
        { "SELECT c FROM COMPOSITION c WHERE c/a MATCHES {1, NULL}", [PathColumn, MatchesValues, NullLiteral] },
        { "SELECT LENGTH(CONCAT(c/a, NULL)) FROM COMPOSITION c", [FunctionColumn, StringFunction, NullLiteral] },
        { "SELECT c FROM COMPOSITION c[uid/value=NULL]", [PathColumn, ClassPredicate, NullLiteral] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void GivenQuery_WhenFeaturesRead_ThenTheyAreExactlyTheConstructsUsed(string text, AqlFeature[] expected)
    {
        Aql.Parse(text).Features.OrderBy(f => f).ShouldBe(expected.Distinct().OrderBy(f => f));
    }

    [Fact]
    public void GivenFeatureCases_WhenCombined_ThenEveryFeatureIsCovered()
    {
        HashSet<AqlFeature> covered = Cases.SelectMany(row => (AqlFeature[])row[1]).ToHashSet();

        Enum.GetValues<AqlFeature>().Where(feature => !covered.Contains(feature)).ShouldBeEmpty();
    }

    [Fact]
    public void GivenQuery_WhenFeaturesReadTwice_ThenTheSameImmutableSetIsReturned()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM COMPOSITION c");

        query.Features.ShouldBeSameAs(query.Features);
        query.Features.ShouldBeAssignableTo<ImmutableHashSet<AqlFeature>>();
    }

    [Fact]
    public void GivenQueryRebuiltWithBoundEhrId_WhenFeaturesRead_ThenTheyDescribeTheRebuiltQuery()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM EHR e CONTAINS COMPOSITION c");

        // Read before WithFrom: once the original's cached set exists, a WithFrom that copied it would leak the old set.
        ImmutableHashSet<AqlFeature> original = query.Features;
        AqlQuery bound = query.WithFrom(query.From.WithEhrId(AqlEhrIdPredicate.Implicit(new AqlParameter("ehrId", AqlPosition.None))));

        original.ShouldNotContain(EhrIdPredicate);
        bound.Features.ShouldContain(EhrIdPredicate);
        query.Features.ShouldNotContain(EhrIdPredicate);
    }

    /// <summary>
    /// <c>COUNT(e)</c> on an EHR variable counts rows and reads no EHR metadata, so the scan skips its argument. A node
    /// shared with a real path elsewhere must still be classified there: skipping it must not mark it scanned.
    /// </summary>
    [Theory]
    [InlineData("where")]
    [InlineData("order-by")]
    public void GivenEhrVariableSharedBetweenCountAndAnOrdinaryPath_WhenFeaturesRead_ThenTheOrdinaryUseIsStillClassified(string clause)
    {
        AqlIdentifiedPath ehr = new AqlIdentifiedPath("e", null, null, At);
        AqlSelect select = new AqlSelect(false, [new AqlColumn(new AqlAggregate(AqlAggregateFunction.Count, ehr, false, At), null, At)], At);
        AqlClassExpression from = new AqlClassExpression("EHR", "e", null, null, null, At);
        AqlQuery query = clause == "where"
            ? new AqlQuery(select, from, new AqlExists(ehr, At), [], null, null, At)
            : new AqlQuery(select, from, null, [new AqlOrderBy(ehr, AqlSortDirection.Ascending, At)], null, null, At);

        query.Features.OrderBy(f => f).ShouldBe(
            (clause == "where" ? new[] { CountPath, Exists, EhrMetadataPath } : new[] { CountPath, OrderBy, EhrMetadataPath }).OrderBy(f => f));
    }

    [Fact]
    public void GivenDeeplyNestedNotConditions_WhenFeaturesRead_ThenTheyAreFoundWithoutRecursion()
    {
        AqlCondition condition = new AqlComparison(PathC(), AqlComparisonOperator.Equal, new AqlNullLiteral(At), At);
        for (int i = 0; i < DeepNesting; i++)
        {
            condition = i % 2 == 0 ? new AqlNot(condition, At) : new AqlAnd([condition, new AqlExists(PathC(), At)], At);
        }

        AqlQuery query = new AqlQuery(Select(PathC()), Composition(), condition, [], null, null, At);

        query.Features.OrderBy(f => f).ShouldBe(new[] { PathColumn, WhereNot, WhereAnd, Exists, Comparison, NullLiteral }.OrderBy(f => f));
    }

    [Fact]
    public void GivenDeeplyNestedFunctions_WhenFeaturesRead_ThenTheyAreFoundWithoutRecursion()
    {
        AqlOperand operand = new AqlNullLiteral(At);
        for (int i = 0; i < DeepNesting; i++)
        {
            operand = new AqlFunctionCall(i % 2 == 0 ? AqlFunction.Abs : AqlFunction.Length, [operand], At);
        }

        AqlQuery query = new AqlQuery(Select((AqlFunctionCall)operand), Composition(), null, [], null, null, At);

        query.Features.OrderBy(f => f).ShouldBe(new[] { FunctionColumn, NumericFunction, StringFunction, NullLiteral }.OrderBy(f => f));
    }

    [Fact]
    public void GivenDeeplyNestedContainment_WhenFeaturesRead_ThenTheyAreFoundWithoutRecursion()
    {
        AqlContainment containment = new AqlClassExpression("VERSION", "v", null, null, null, AqlVersionSelector.AllVersions, null, At);
        for (int i = 0; i < DeepNesting; i++)
        {
            containment = i % 2 == 0
                ? new AqlClassExpression("COMPOSITION", null, null, null, containment, At)
                : new AqlContainmentOr([containment, new AqlClassExpression("ACTION", null, null, null, null, At)], At);
        }

        AqlClassExpression from = new AqlClassExpression("EHR", "e", null, null, containment, At);
        AqlQuery query = new AqlQuery(Select(new AqlIdentifiedPath("v", null, null, At)), from, null, [], null, null, At);

        query.Features.OrderBy(f => f).ShouldBe(new[] { PathColumn, Contains, ContainmentOr, AqlFeature.Version, AllVersions }.OrderBy(f => f));
    }

    [Fact]
    public void GivenDeeplyNestedPathPredicates_WhenFeaturesRead_ThenTheyAreFoundWithoutRecursion()
    {
        AqlPredicate predicate = new AqlPredicate(null, null, [new AqlPredicateComparison(Segments("a"), AqlComparisonOperator.Equal, new AqlNullLiteral(At), At)], At);
        for (int i = 0; i < DeepNesting; i++)
        {
            AqlPath path = new AqlPath([new AqlPathSegment("items", predicate, At)], At);
            predicate = new AqlPredicate(null, null, [new AqlPredicateComparison(path, AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At)], At);
        }

        AqlIdentifiedPath column = new AqlIdentifiedPath("c", predicate, null, At);
        AqlQuery query = new AqlQuery(Select(column), Composition(), null, [], null, null, At);

        query.Features.OrderBy(f => f).ShouldBe(new[] { PathColumn, NullLiteral }.OrderBy(f => f));
    }

    public static TheoryData<string> SharedSubtreeShapes => new TheoryData<string> { "where", "function", "containment", "predicate" };

    /// <summary>
    /// The scanner holds mutable per-scan state, so every scan must get its own. Two fresh <see cref="AqlQuery.WithFrom"/>
    /// copies share one large SELECT and WHERE tree but declare <c>e</c> differently, and neither has a computed set yet,
    /// so released together they scan the same nodes at the same time. Each must still report exactly its own features:
    /// a shared visited set, worklist or EHR variable set would drop or leak <c>EhrIdPath</c>/<c>EhrMetadataPath</c>.
    /// </summary>
    [Fact]
    public async Task GivenTwoQueriesSharingOneTree_WhenFeaturesReadConcurrently_ThenEachScanIsIndependentlyCorrect()
    {
        AqlQuery parsed = Aql.Parse(
            "SELECT e/ehr_id/value FROM EHR e CONTAINS COMPOSITION c WHERE " + string.Join(" OR ", Enumerable.Repeat("e/time_created/value > '2020'", 1500)));
        AqlClassExpression composition = new AqlClassExpression("COMPOSITION", "e", null, null, null, At);

        // parsed.Features is never read, and every round builds new copies, so no scan can be answered from a cache.
        for (int round = 0; round < 50; round++)
        {
            AqlQuery ehr = parsed.WithFrom(parsed.From);
            AqlQuery plain = parsed.WithFrom(composition);
            using Barrier start = new Barrier(2);
            Task<ImmutableHashSet<AqlFeature>> ehrScan = Task.Run(() => ScanWhenReleased(ehr, start));
            Task<ImmutableHashSet<AqlFeature>> plainScan = Task.Run(() => ScanWhenReleased(plain, start));

            (await ehrScan).OrderBy(f => f).ShouldBe(new[] { PathColumn, EhrIdPath, Contains, WhereOr, Comparison, EhrMetadataPath }.OrderBy(f => f));
            (await plainScan).OrderBy(f => f).ShouldBe(new[] { PathColumn, WhereOr, Comparison }.OrderBy(f => f));
        }
    }

    /// <summary>
    /// A programmatic AST may reuse one node as several children. Built so each level holds the previous level twice,
    /// it has only <see cref="SharedDepth"/> distinct nodes but 2^<see cref="SharedDepth"/> root-to-leaf paths; the scan
    /// must visit each node once, so it finishes at once rather than never. It runs on a worker with a deadline so a
    /// regression fails instead of hanging the run.
    /// </summary>
    [Theory]
    [MemberData(nameof(SharedSubtreeShapes))]
    public async Task GivenSubtreesSharedAtEveryLevel_WhenFeaturesRead_ThenEachNodeIsScannedOnce(string shape)
    {
        AqlQuery query = shape switch
        {
            "where" => new AqlQuery(Select(PathC()), Composition(), SharedConditions(), [], null, null, At),
            "function" => new AqlQuery(Select(SharedFunctions()), Composition(), null, [], null, null, At),
            "containment" => new AqlQuery(Select(PathC()), new AqlClassExpression("EHR", "e", null, null, SharedContainment(), At), null, [], null, null, At),
            _ => new AqlQuery(Select(new AqlIdentifiedPath("c", SharedPredicates(), null, At)), Composition(), null, [], null, null, At),
        };

        Task<ImmutableHashSet<AqlFeature>> scan = Task.Run(() => query.Features);

        using var deadline = new CancellationTokenSource();
        Task first = await Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(30), deadline.Token));
        await deadline.CancelAsync();

        first.ShouldBeSameAs(scan, "the scan expanded shared subtrees");
        (await scan).ShouldContain(shape switch
        {
            "where" => WhereOr,
            "function" => StringFunction,
            "containment" => ContainmentAnd,
            _ => NullLiteral,
        });
    }

    // Both workers wait here, so their scans start together; the timeout turns a starved pool into a failure, not a hang.
    private static ImmutableHashSet<AqlFeature> ScanWhenReleased(AqlQuery query, Barrier start)
    {
        start.SignalAndWait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the other scan never started");
        return query.Features;
    }

    private static AqlCondition SharedConditions()
    {
        AqlCondition condition = new AqlExists(PathC(), At);
        for (int i = 0; i < SharedDepth; i++)
        {
            condition = new AqlOr([condition, new AqlNot(condition, At)], At);
        }

        return condition;
    }

    private static AqlFunctionCall SharedFunctions()
    {
        AqlFunctionCall call = new AqlFunctionCall(AqlFunction.Now, [], At);
        for (int i = 0; i < SharedDepth; i++)
        {
            call = new AqlFunctionCall(AqlFunction.Concat, [call, call], At);
        }

        return call;
    }

    private static AqlContainment SharedContainment()
    {
        AqlContainment containment = new AqlClassExpression("COMPOSITION", null, null, null, null, At);
        for (int i = 0; i < SharedDepth; i++)
        {
            containment = new AqlContainmentAnd([containment, new AqlClassExpression("SECTION", null, null, null, containment, At)], At);
        }

        return containment;
    }

    private static AqlPredicate SharedPredicates()
    {
        AqlPredicate predicate = new AqlPredicate(null, null, [new AqlPredicateComparison(Segments("a"), AqlComparisonOperator.Equal, new AqlNullLiteral(At), At)], At);
        for (int i = 0; i < SharedDepth; i++)
        {
            AqlPath path = new AqlPath([new AqlPathSegment("items", predicate, At), new AqlPathSegment("items", predicate, At)], At);
            predicate = new AqlPredicate(null, null, [new AqlPredicateComparison(path, AqlComparisonOperator.Equal, new AqlIntegerLiteral(1, At), At)], At);
        }

        return predicate;
    }

    private static AqlIdentifiedPath PathC() => new AqlIdentifiedPath("c", null, Segments("a"), At);

    private static AqlPath Segments(string name) => new AqlPath([new AqlPathSegment(name, null, At)], At);

    private static AqlClassExpression Composition() => new AqlClassExpression("COMPOSITION", "c", null, null, null, At);

    private static AqlSelect Select(IAqlColumnExpression expression) =>
        new AqlSelect(false, [new AqlColumn(expression, null, At)], At);
}
