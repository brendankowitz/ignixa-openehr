// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.SqlTypes;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// An EHR's status is the latest, queryable <c>dbo.ObjectVersion</c> row every query already joins as its EHR filter;
/// <c>e/ehr_status/...</c>, a contained or root <c>EHR_STATUS</c> variable all read that one row, through the same
/// allowlist of scalar paths. Under a VERSION the status is that version's own row instead, so history keeps its own
/// identity while the EHR stays gated by its current status. Whole statuses, <c>other_details</c> and every other path
/// are refused by name.
/// </summary>
public sealed partial class AqlSqlCompilerEhrStatusTests
{
    private const string FromStatus =
        "FROM dbo.Ehr AS e1 INNER JOIN dbo.ObjectVersion AS s2 ON s2.TenantId = @tenantId AND s2.EhrId = e1.EhrId "
        + "AND s2.ObjectUid = e1.EhrStatusUid AND s2.IsLatest = 1 AND JSON_VALUE(s2.DataJson, '$.is_queryable') = 'true'";

    private static readonly IReadOnlyDictionary<string, OracleCapture> Captures =
        OracleCorpus.LoadCaptures().ToDictionary(c => c.Id, StringComparer.Ordinal);

    [Theory]
    [InlineData("comp-uid-for-ehr")]
    [InlineData("contains-ehr-and-or")]
    [InlineData("contains-ehr-and")]
    [InlineData("contains-nested-where")]
    [InlineData("ehr-empty-subject")]
    [InlineData("ehr-predicate-by-id")]
    [InlineData("ehr-status-fields")]
    [InlineData("ehr-status-subject-matches")]
    [InlineData("ehr-subjects")]
    [InlineData("ehr-system-id")]
    [InlineData("ehr-time-created-order")]
    [InlineData("limit-subjects")]
    [InlineData("select-date-literals")]
    [InlineData("select-null-literals")]
    [InlineData("select-null-only")]
    [InlineData("version-ehr-status")]
    [InlineData("where-boolean-false")]
    [InlineData("where-boolean")]
    public void GivenAnOracleCaptureOverEhrStatusScalars_WhenCompiling_ThenItCompilesWithTheStatusPathsBound(string id)
    {
        string sql = Compile(Fill(Captures[id].Query)).Sql;

        // A root EHR id adds its seek to every row source; the status row is otherwise the one every query joins.
        Regex.Replace(sql, @" AND \w+\.EhrId = @p\d+(?![0-9])", string.Empty).ShouldContain(FromStatus);
        sql.ShouldNotContain("subject");
        sql.ShouldNotContain("external_ref");
        sql.ShouldNotContain("'1111");
    }

    [Theory]
    [InlineData("ehr-status-object", "EHR_STATUS")]
    [InlineData("ehr-status-other-details", "EHR_STATUS")]
    [InlineData("agg-grouped-by-subject", "Mixing an aggregate with a path or function column")]
    [InlineData("ehr-composition-counts", "Mixing an aggregate with a path or function column")]
    [InlineData("ehr-status-modifiable-count", "Mixing an aggregate with a path or function column")]
    public void GivenAnOracleCaptureStillOutsideTheStatusSubset_WhenCompiling_ThenItIsRefusedByName(string id, string fragment) =>
        Should.Throw<AqlNotSupportedException>(() => Compile(Fill(Captures[id].Query))).Message.ShouldContain(fragment);

    [Fact]
    public void GivenTheExponentCapture_WhenCompiling_ThenItBindsTheExactRealValue()
    {
        CompiledAqlQuery compiled = Compile(Captures["select-negative-literals"].Query);

        compiled.Parameters.Select(parameter => parameter.Value).OfType<SqlDecimal>()
            .Select(exact => exact.Value).ShouldContain(150m);
    }

    [Fact]
    public void GivenTheSameStatusScalarThroughEhrContainedAndRootVariables_WhenCompiling_ThenTheStatementsAreIdentical()
    {
        const string Where = " WHERE {0}/is_queryable = true AND {0}/subject/external_ref/id/value = 'a' ORDER BY {0}/name/value";
        CompiledAqlQuery viaEhr = Compile("SELECT e/ehr_status/subject/external_ref/id/value FROM EHR e" + Format(Where, "e/ehr_status"));
        CompiledAqlQuery contained = Compile("SELECT s/subject/external_ref/id/value FROM EHR e CONTAINS EHR_STATUS s" + Format(Where, "s"));
        CompiledAqlQuery root = Compile("SELECT s/subject/external_ref/id/value FROM EHR_STATUS s" + Format(Where, "s"));

        contained.Sql.ShouldBe(viaEhr.Sql);
        root.Sql.ShouldBe(viaEhr.Sql);
        Describe(contained.Parameters).ShouldBe(Describe(viaEhr.Parameters));
        Describe(root.Parameters).ShouldBe(Describe(viaEhr.Parameters));
    }

    [Fact]
    public void GivenStatusScalars_WhenCompiling_ThenTheyAreParameterizedReadsOfTheCurrentStatusRowAlone()
    {
        CompiledAqlQuery compiled = Compile(
            "SELECT s/name/value, s/archetype_node_id, s/is_modifiable, s/is_queryable, s/subject/external_ref/namespace, "
            + "s/subject/external_ref/type, s/subject/external_ref/id/scheme FROM EHR_STATUS s WHERE s/subject/external_ref/id/value = 'subject-1'");
        string sql = compiled.Sql;

        sql.ShouldContain(FromStatus);
        Regex.Matches(sql, @"dbo\.ObjectVersion\b").Count.ShouldBe(1, sql);
        Regex.Matches(sql, @"OUTER APPLY \(SELECT j\.\[value\] AS v, j\.\[type\] AS t, (?:(?!OUTER APPLY).)*?FROM OPENJSON\(s2\.DataJson, @p\d+\) AS j ").Count.ShouldBe(8, sql);
        Regex.Matches(sql, "OUTER APPLY").Count.ShouldBe(8, sql);
        sql.ShouldNotContain("subject");
        sql.ShouldNotContain("archetype_node_id");
        compiled.Parameters.Select(p => p.Value).ShouldContain("$.subject.external_ref.id");
        compiled.Parameters.Select(p => p.Value).ShouldContain("subject-1");
    }

    [Fact]
    public void GivenTheStatusUid_WhenCompiling_ThenItIsTheStoredVersionUidOfTheCurrentStatus()
    {
        string sql = Compile("SELECT s/uid/value, e/ehr_status/uid/value FROM EHR e CONTAINS EHR_STATUS s").Sql;

        sql.ShouldStartWith("SELECT s2.VersionUid AS v0, CASE WHEN s2.VersionUid IS NOT NULL THEN 1 END AS t0, s2.VersionUid AS v1, ");
        sql.ShouldNotContain("OPENJSON");
        sql.ShouldContain(FromStatus);
    }

    [Fact]
    public void GivenAnEhrStatusUnderAVersion_WhenCompiling_ThenItReadsThatVersionsOwnStatusRowWhileTheEhrStaysGatedByItsCurrentStatus()
    {
        string sql = Compile(
            "SELECT v/uid/value, s/uid/value, s/subject/external_ref/id/value FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS EHR_STATUS s").Sql;

        sql.ShouldContain(FromStatus);
        sql.ShouldContain(
            " INNER JOIN dbo.ObjectVersion AS v3 ON v3.TenantId = @tenantId AND v3.EhrId = e1.EhrId"
            + " INNER JOIN dbo.ObjectVersion AS h4 ON h4.TenantId = @tenantId AND h4.EhrId = v3.EhrId AND h4.ObjectUid = v3.ObjectUid "
            + "AND h4.TrunkVersion = v3.TrunkVersion AND h4.ObjectUid = e1.EhrStatusUid AND h4.DataJson IS NOT NULL");
        sql.ShouldStartWith("SELECT v3.VersionUid AS v0, CASE WHEN v3.VersionUid IS NOT NULL THEN 1 END AS t0, h4.VersionUid AS v1, ");
        sql.ShouldContain("OPENJSON(h4.DataJson, ");
        sql.ShouldNotContain("OPENJSON(s2.DataJson");
        sql.ShouldNotContain("v3.IsLatest");
    }

    [Fact]
    public void GivenAnEhrStatusUnderTheLatestVersionOfAnEhrNamedById_WhenCompiling_ThenTheStatusRowSeeksTheBoundEhr()
    {
        CompiledAqlQuery compiled = Compile(
            "SELECT v/uid/value, s/subject/external_ref/id/value FROM EHR e[ehr_id/value='6f1f6a51-2a43-4d0e-9a39-1b2c3d4e5f60'] CONTAINS VERSION v CONTAINS EHR_STATUS s");
        string ehr = compiled.Parameters.Where(p => p.SqlDbType == System.Data.SqlDbType.UniqueIdentifier).ShouldHaveSingleItem().ParameterName;

        compiled.Sql.ShouldContain("AND v3.IsLatest = 1");
        compiled.Sql.ShouldContain(
            $" INNER JOIN dbo.ObjectVersion AS h4 ON h4.TenantId = @tenantId AND h4.EhrId = {ehr} AND h4.EhrId = v3.EhrId AND h4.ObjectUid = v3.ObjectUid "
            + "AND h4.TrunkVersion = v3.TrunkVersion AND h4.ObjectUid = e1.EhrStatusUid AND h4.DataJson IS NOT NULL");
    }

    [Fact]
    public void GivenAnAnonymousEhrStatusUnderANamedVersion_WhenCompiling_ThenTheVersionMustBeAStatusVersionWithData()
    {
        string sql = Compile("SELECT v/uid/value FROM EHR e CONTAINS VERSION v CONTAINS EHR_STATUS").Sql;

        sql.ShouldContain("(v3.ObjectUid = e1.EhrStatusUid AND v3.DataJson IS NOT NULL)");
        sql.ShouldNotContain("dbo.ObjectVersion AS h");
    }

    [Fact]
    public void GivenAnAnonymousVersionOfTheStatus_WhenCompiling_ThenItIsAnExistsOverStatusVersions()
    {
        string sql = Compile("SELECT e/ehr_id/value FROM EHR e CONTAINS VERSION[ALL_VERSIONS] CONTAINS EHR_STATUS").Sql;

        sql.ShouldContain(
            "EXISTS (SELECT 1 FROM dbo.ObjectVersion AS v3 WHERE v3.TenantId = @tenantId AND v3.EhrId = e1.EhrId "
            + "AND (v3.ObjectUid = e1.EhrStatusUid AND v3.DataJson IS NOT NULL))");
    }

    [Fact]
    public void GivenAnEhrStatusInAContainmentOr_WhenCompiling_ThenTheBranchHoldsForEveryEhr()
    {
        // Every EHR a query can see has a current, queryable status, which the FROM row already requires.
        string sql = Compile("SELECT e/ehr_id/value FROM EHR e CONTAINS (EHR_STATUS s OR COMPOSITION c)").Sql;

        sql.ShouldContain("(1 = 1 OR EXISTS (SELECT 1 FROM dbo.Node AS ");
    }

    [Fact]
    public void GivenAStatusScalarInADisjunction_WhenCompiling_ThenItIsAnOuterApplySoAMissingValueDropsNoEhr()
    {
        string sql = Compile(
            "SELECT e/ehr_id/value FROM EHR e WHERE e/ehr_status/subject/external_ref/id/value = 'a' OR e/ehr_id/value = '6f1f6a51-2a43-4d0e-9a39-1b2c3d4e5f60'").Sql;

        sql.ShouldContain(" OUTER APPLY (SELECT j.[value] AS v, j.[type] AS t, ");
        sql.ShouldNotContain("CROSS APPLY");
    }

    [Theory]
    [InlineData("SELECT s FROM EHR_STATUS s", "EHR_STATUS")]
    [InlineData("SELECT e/ehr_status FROM EHR e", "EHR_STATUS")]
    [InlineData("SELECT s/other_details FROM EHR_STATUS s", "The EHR_STATUS path other_details is not lowered to SQL")]
    [InlineData("SELECT e/ehr_status/other_details FROM EHR e", "The EHR_STATUS path other_details is not lowered to SQL")]
    [InlineData("SELECT s/other_details/items FROM EHR_STATUS s", "is not lowered to SQL")]
    [InlineData("SELECT s/subject FROM EHR_STATUS s", "is not lowered to SQL")]
    [InlineData("SELECT s/subject/external_ref/id FROM EHR_STATUS s", "is not lowered to SQL")]
    [InlineData("SELECT s/uid FROM EHR_STATUS s", "is not lowered to SQL")]
    [InlineData("SELECT s/name FROM EHR_STATUS s", "is not lowered to SQL")]
    [InlineData("SELECT s/name/value/x FROM EHR_STATUS s", "is not lowered to SQL")]
    [InlineData("SELECT s/Name/value FROM EHR_STATUS s", "is not lowered to SQL")]
    [InlineData("SELECT s/name[at0001]/value FROM EHR_STATUS s", "has a predicate")]
    [InlineData("SELECT s/name/value FROM EHR_STATUS s[openEHR-EHR-EHR_STATUS.generic.v1]", "archetype")]
    [InlineData("SELECT s/name/value FROM EHR e CONTAINS EHR_STATUS s CONTAINS ELEMENT x", "EHR_STATUS contains nothing")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS EHR_STATUS s", "An EHR_STATUS may only be contained directly by EHR or VERSION")]
    [InlineData("SELECT o/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT o CONTAINS EHR_STATUS s", "An EHR_STATUS may only be contained directly by EHR or VERSION")]
    [InlineData("SELECT s/name/value FROM EHR e CONTAINS (EHR_STATUS s OR COMPOSITION c)", "declared inside an OR containment branch")]
    [InlineData("SELECT s/name/value, COUNT(*) FROM EHR_STATUS s", "Mixing an aggregate with a path or function column")]
    [InlineData("SELECT COUNT(s) FROM EHR_STATUS s", "EHR_STATUS")]
    public void GivenAStatusShapeOutsideTheLoweredScalars_WhenCompiling_ThenItIsRefusedByName(string aql, string fragment) =>
        Should.Throw<AqlNotSupportedException>(() => Compile(aql)).Message.ShouldContain(fragment);

    private static CompiledAqlQuery Compile(string aql) =>
        AqlSqlCompiler.Compile(Parse(aql), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);

    private static string Format(string template, string variable) => string.Format(CultureInfo.InvariantCulture, template, variable);

    private static string[] Describe(IEnumerable<SqlParameter> parameters) =>
        [.. parameters.Select(p => $"{p.ParameterName}|{p.SqlDbType}|{Convert.ToString(p.Value, CultureInfo.InvariantCulture)}")];

    /// <summary>Stands each corpus placeholder in for a fixed GUID; compilation never looks the ids up.</summary>
    private static string Fill(string text) => Placeholder().Replace(
        text, m => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(m.Value)).AsSpan(0, 16)).ToString("D"));

    [GeneratedRegex(@"\{\{[^{}]+\}\}")]
    private static partial Regex Placeholder();
}
