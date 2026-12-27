// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A structured value that is not a LOCATABLE (<c>c/context</c>, a DV_QUANTITY) is selected and made distinct as its
/// stored JSON, but that JSON is never an operand: a DV_DATE_TIME sorts by its own <c>value</c>, and every other
/// operation over one is refused naming its feature.
/// </summary>
public sealed class AqlSqlCompilerStructuredValueTests
{
    private const string FromC = " FROM EHR e CONTAINS COMPOSITION c";
    private const string FromO = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o";
    private const string FromV = " FROM EHR e CONTAINS VERSION v";
    private const string FromF = " FROM EHR e CONTAINS FOLDER f";
    private const string Name = "SELECT c/name/value" + FromO + " WHERE ";
    private const string Item = "o/data[at0001]/events[at0006]/data[at0003]/items[at0004]";
    private const string EventTime = "o/data[at0001]/events[at0006]/time";

    /// <summary>Structured values other than a DV_DATE_TIME, each typed by the RM or known only to be some DATA_VALUE.</summary>
    public static TheoryData<string> Structured =>
    [
        "c/context",
        "c/composer",
        "c/language",
        "c/category/defining_code",
        "c/uid",
        Item + "/value",
        Item + "/value/normal_range",
        Item + "/value/lower",
    ];

    [Theory]
    [MemberData(nameof(Structured))]
    public void GivenAStructuredValue_WhenOrdering_ThenOrderByIsRefused(string path)
    {
        ShouldRefuse("SELECT c/name/value" + FromO + " ORDER BY " + path, AqlFeature.OrderBy);
        ShouldRefuse("SELECT c/name/value" + FromO + " ORDER BY c/name/value, " + path + " DESC LIMIT 1", AqlFeature.OrderBy);
        ShouldRefuse("SELECT TOP 1 BACKWARD c/name/value" + FromO + " ORDER BY " + path, AqlFeature.OrderBy);
        ShouldRefuse("SELECT DISTINCT " + path + FromO + " ORDER BY " + path, AqlFeature.OrderBy);
        ShouldRefuse("SELECT DISTINCT c/name/value" + FromO + " ORDER BY " + path, AqlFeature.OrderBy);
    }

    [Theory]
    [MemberData(nameof(Structured))]
    [InlineData("c/context/start_time")]
    [InlineData(EventTime)]
    [InlineData("e/time_created")]
    public void GivenAStructuredValue_WhenUsedAsAnOperand_ThenTheOperationIsRefusedByName(string path)
    {
        foreach ((string condition, AqlFeature feature) in new[]
        {
            ("{0} = 'zq-secret'", AqlFeature.Comparison),
            ("{0} != 'zq-secret'", AqlFeature.Comparison),
            ("{0} >= '2026-01-01T00:00:00Z'", AqlFeature.Comparison),
            ("{0} >= '2026-01-01'", AqlFeature.Comparison),
            ("{0} > 9", AqlFeature.Comparison),
            ("{0} LIKE 'zq-secret*'", AqlFeature.Like),
            ("{0} matches {{'zq-secret', 'y'}}", AqlFeature.MatchesValues),
            ("LENGTH({0}) > 1", AqlFeature.StringFunction),
            ("ABS({0}) > 1", AqlFeature.NumericFunction),
            ("{0} < NOW()", AqlFeature.FunctionComparison),
        })
        {
            string test = Format(condition, path);
            ShouldRefuse(Name + test, feature);
            ShouldRefuse(Name + "NOT " + test, feature);
            ShouldRefuse(Name + "EXISTS c/context AND NOT (c/name/value = 'x' OR " + test + ")", feature);
        }

        ShouldRefuse("SELECT CONCAT(" + path + ", 'zq-secret')" + FromO, AqlFeature.StringFunction);
        ShouldRefuse("SELECT ROUND(" + path + ")" + FromO, AqlFeature.NumericFunction);
        ShouldRefuse("SELECT MIN(" + path + ")" + FromO, AqlFeature.Min);
        ShouldRefuse("SELECT MAX(" + path + ")" + FromO, AqlFeature.Max);
        ShouldRefuse("SELECT SUM(" + path + ")" + FromO, AqlFeature.Sum);
        ShouldRefuse("SELECT AVG(" + path + ")" + FromO, AqlFeature.Avg);
    }

    /// <summary>The two comparisons that compiled and matched nothing, which hid the mistake in the query.</summary>
    [Theory]
    [InlineData("c/context = 'x'", "'context'")]
    [InlineData("c/context/start_time >= '2026-01-01T00:00:00Z'", "'start_time'")]
    [InlineData("NOT c/context = 'x'", "'context'")]
    [InlineData("NOT c/context/start_time >= '2026-01-01T00:00:00Z'", "'start_time'")]
    public void GivenAWholeStructuredComparison_WhenCompiling_ThenItIsRefusedAndNotAlwaysFalse(string condition, string named) =>
        ShouldRefuse("SELECT c/name/value" + FromC + " WHERE " + condition, AqlFeature.Comparison).Message.ShouldContain(named);

    /// <summary>The two statements that were pinned as supported until their answers were found to come from JSON text.</summary>
    [Theory]
    [InlineData("SELECT c/name/value" + FromO + " ORDER BY " + Item + "/value", AqlFeature.OrderBy)]
    [InlineData("SELECT c/name/value" + FromO + " WHERE c/composer = 'x' AND c/name LIKE 'x*'", AqlFeature.Comparison)]
    public void GivenAFormerlyPinnedStructuredOperation_WhenCompiling_ThenItIsRefused(string aql, AqlFeature feature) =>
        ShouldRefuse(aql, feature);

    [Theory]
    [InlineData("v[commit_audit/time_committed >= '2026-01-01T00:00:00Z']")]
    [InlineData("v[commit_audit/time_committed >= '2026-01-01']")]
    [InlineData("v[commit_audit/committer = 'zq-secret']")]
    public void GivenAStructuredValueInAVersionPredicate_WhenCompiling_ThenTheVersionPredicateIsRefused(string version) =>
        ShouldRefuse("SELECT v/uid/value FROM EHR e CONTAINS VERSION " + version, AqlFeature.VersionPredicate);

    [Theory]
    [InlineData("v/commit_audit/committer", FromV)]
    [InlineData("v/commit_audit/change_type/defining_code", FromV)]
    public void GivenAStructuredAuditValue_WhenOrderingOrComparing_ThenItIsRefused(string path, string from)
    {
        ShouldRefuse("SELECT v/uid/value" + from + " ORDER BY " + path, AqlFeature.OrderBy);
        ShouldRefuse("SELECT v/uid/value" + from + " WHERE " + path + " = 'zq-secret'", AqlFeature.Comparison);
        ShouldRefuse("SELECT MAX(" + path + ")" + from, AqlFeature.Max);
    }

    [Fact]
    public void GivenAPredicateBeforeAStructuredValue_WhenRefusing_ThenOnlyTheLastAttributeIsNamed()
    {
        AqlNotSupportedException error = ShouldRefuse(
            "SELECT c/name/value" + FromO + " ORDER BY o/data[openEHR-EHR-HISTORY.zq_secret.v1]/events[at0006]/data[at0003]/items[at0004]/value",
            AqlFeature.OrderBy);

        error.Message.ShouldContain("'value'");
        error.Message.ShouldNotContain("zq_secret");
    }

    [Theory]
    [InlineData("c/context/start_time", FromC)]
    [InlineData("c/context/end_time", FromC)]
    [InlineData("c/feeder_audit/originating_system_audit/time", FromC)]
    [InlineData(EventTime, FromO)]
    [InlineData("o/data[at0001]/origin", FromO)]
    [InlineData("v/commit_audit/time_committed", FromV)]
    [InlineData("f/feeder_audit/originating_system_audit/time", FromF)]
    [InlineData("e/time_created", " FROM EHR e")]
    public void GivenAWholeDateTime_WhenOrdering_ThenTheStatementIsTheOneItsValueCompilesTo(string path, string from)
    {
        foreach (string template in new[]
        {
            "SELECT e/ehr_id/value" + from + " ORDER BY {0}",
            "SELECT e/ehr_id/value" + from + " ORDER BY e/ehr_id/value DESC, {0} DESC",
            "SELECT e/ehr_id/value" + from + " ORDER BY {0}, {0} DESC",
            "SELECT TOP 3 BACKWARD e/ehr_id/value" + from + " ORDER BY {0}",
        })
        {
            CompiledAqlQuery whole = Compile(Format(template, path));
            CompiledAqlQuery value = Compile(Format(template, path + "/value"));

            whole.Sql.ShouldBe(value.Sql);
            whole.Parameters.Select(p => p.Value).ShouldBe(value.Parameters.Select(p => p.Value));
        }
    }

    [Theory]
    [InlineData("c/context/start_time", FromC)]
    [InlineData("v/commit_audit/time_committed", FromV)]
    [InlineData("e/time_created", " FROM EHR e")]
    public void GivenDistinctWholeDateTimes_WhenOrdering_ThenTheGroupsAreUnchangedAndOnlyTheKeyReadsTheirValue(string path, string from)
    {
        string plain = Compile("SELECT DISTINCT " + path + from).Sql;
        string ordered = Compile("SELECT DISTINCT " + path + from + " ORDER BY " + path + " DESC").Sql;

        Groups(ordered).ShouldBe(Groups(plain));
        ordered[..ordered.IndexOf(" FROM ", StringComparison.Ordinal)].ShouldBe(plain[..plain.IndexOf(" FROM ", StringComparison.Ordinal)]);
        ordered.ShouldContain("OPENJSON(CASE WHEN d.t0 = 5 THEN d.v0 END, ");
    }

    [Fact]
    public void GivenARepeatedDistinctSort_WhenCompiling_ThenTheValueIsReadOnce()
    {
        string sql = Compile("SELECT DISTINCT c/context/start_time" + FromC + " ORDER BY c/context/start_time DESC, c/context/start_time").Sql;

        sql.Split("OPENJSON(CASE WHEN d.t0 = 5").Length.ShouldBe(2);
    }

    [Fact]
    public void GivenDistinctWithoutTheSortedDateTime_WhenCompiling_ThenTheSelectionRuleStillApplies() =>
        Should.Throw<AqlNotSupportedException>(() => Compile("SELECT DISTINCT c/name/value" + FromC + " ORDER BY c/context/start_time"))
            .Message.ShouldContain("must be one of the selected paths");

    [Theory]
    [MemberData(nameof(Structured))]
    [InlineData("c/context/start_time")]
    [InlineData("e/time_created")]
    public void GivenAStructuredValue_WhenSelectedCountedOrTested_ThenItStillCompiles(string path)
    {
        foreach (string aql in new[]
        {
            "SELECT " + path + FromO,
            "SELECT DISTINCT " + path + FromO,
            "SELECT COUNT(" + path + ")" + FromO,
            "SELECT COUNT(DISTINCT " + path + ")" + FromO,
            Name + "EXISTS " + path,
            Name + "NOT EXISTS " + path,
        })
        {
            Should.NotThrow(() => Compile(aql), aql);
        }
    }

    /// <summary>A scalar inside a structured value, and a repeated attribute in WHERE, keep the uses they had.</summary>
    [Theory]
    [InlineData("SELECT c/name/value" + FromO + " ORDER BY " + Item + "/value/magnitude")]
    [InlineData("SELECT c/name/value" + FromO + " ORDER BY " + Item + "/value/value")]
    [InlineData("SELECT MAX(" + Item + "/value/magnitude)" + FromO)]
    [InlineData("SELECT c/name/value" + FromC + " WHERE c/composer/name = 'x' AND c/context/start_time/value >= '2026-01-01T00:00:00Z'")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE c/content = 'x'")]
    public void GivenAScalarPath_WhenOrderingComparingOrAggregating_ThenItStillCompiles(string aql) =>
        Should.NotThrow(() => Compile(aql));

    /// <summary>
    /// A sort key that may hold an object is guarded once over the whole matched set, ahead of every other key, whatever
    /// rows the query then takes.
    /// </summary>
    [Theory]
    [InlineData("SELECT c/name/value" + FromO + " ORDER BY " + Item + "/value/value", 1)]
    [InlineData("SELECT TOP 3 c/name/value" + FromO + " ORDER BY c/name/value, " + Item + "/value/value DESC", 1)]
    [InlineData("SELECT c/name/value" + FromO + " ORDER BY " + Item + "/value/value, " + Item + "/value/accuracy, " + Item + "/value/value DESC", 2)]
    [InlineData("SELECT DISTINCT " + Item + "/value/value" + FromO + " ORDER BY " + Item + "/value/value", 1)]
    [InlineData("SELECT TOP 3 BACKWARD c/name/value" + FromO + " ORDER BY " + Item + "/value/value", 1)]
    [InlineData("SELECT DISTINCT TOP 3 BACKWARD " + Item + "/value/accuracy" + FromO + " ORDER BY " + Item + "/value/accuracy", 1)]
    public void GivenASortKeyThatMayHoldAnObject_WhenCompiling_ThenTheMatchedSetIsGuardedBeforeTheOtherKeys(string aql, int keys)
    {
        string sql = Compile(aql).Sql;

        sql[sql.LastIndexOf(" ORDER BY ", StringComparison.Ordinal)..].ShouldStartWith(" ORDER BY CASE WHEN ");
        sql.ShouldContain(AqlUnsupportedValue.StructuredOrder);
        string held = sql[sql.IndexOf("MAX(CASE WHEN ", StringComparison.Ordinal)..];
        held[..held.IndexOf(" OVER ()", StringComparison.Ordinal)].Split(" IN (4, 5)").Length.ShouldBe(keys + 1);
    }

    /// <summary>A key that is certainly a primitive, or a tie the query did not ask to order, is not guarded.</summary>
    [Theory]
    [InlineData("SELECT " + Item + "/value/value" + FromO + " ORDER BY " + Item + "/value/magnitude")]
    [InlineData("SELECT DISTINCT c/name/value, " + Item + "/value/value" + FromO + " ORDER BY c/name/value")]
    [InlineData("SELECT DISTINCT " + Item + "/value/value" + FromO)]
    [InlineData("SELECT TOP 3 BACKWARD " + Item + "/value/value" + FromO + " ORDER BY c/context/start_time")]
    [InlineData("SELECT DISTINCT e/time_created FROM EHR e ORDER BY e/time_created")]
    public void GivenNoSortKeyThatMayHoldAnObject_WhenCompiling_ThenThereIsNoGuard(string aql) =>
        Compile(aql).Sql.ShouldNotContain(AqlUnsupportedValue.StructuredOrder);

    private static AqlNotSupportedException ShouldRefuse(string aql, AqlFeature feature)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(aql), aql);

        error.Feature.ShouldBe(feature, aql + ": " + error.Message);
        error.IsFeaturePublic.ShouldBeTrue(aql);
        error.Message.ShouldContain("structured value", customMessage: aql);
        error.Message.ShouldContain("scalar path");
        error.Message.ShouldNotContain("zq-secret");
        error.Message.ShouldNotContain("[");
        return error;
    }

    private static string Groups(string sql) => sql[sql.IndexOf(" FROM (", StringComparison.Ordinal)..sql.IndexOf(" AS d", StringComparison.Ordinal)];

    private static string Format(string template, string path) =>
        string.Format(CultureInfo.InvariantCulture, template, path);

    private static CompiledAqlQuery Compile(string aql) =>
        AqlSqlCompiler.Compile(Parse(aql), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);
}
