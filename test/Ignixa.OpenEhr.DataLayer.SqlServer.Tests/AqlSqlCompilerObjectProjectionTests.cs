// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A whole RM object is selected as its canonical JSON with type code 5, from the exact version row the variable is
/// bound to, and is never an operand: DISTINCT, ORDER BY, a comparison, a function or a value aggregate over one is
/// refused naming its feature. COUNT and EXISTS keep testing presence.
/// </summary>
public sealed class AqlSqlCompilerObjectProjectionTests
{
    private const string CanonicalObject = "CanonicalObject";
    private const string Scalar = nameof(AqlProjectionKind.Scalar);
    private const string FromC = " FROM EHR e CONTAINS COMPOSITION c";
    private const string FromO = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o";
    private const string Item = "o/data[at0001]/events[at0006]/data[at0003]/items[at0004]";
    private const string Mixed = "f/details/item/value/accuracy";
    private const string FromF = " FROM EHR e CONTAINS FOLDER f";
    private const string FolderKind =
        "EXISTS (SELECT 1 FROM dbo.VersionedObject AS {0} WHERE {0}.TenantId = @tenantId AND {0}.EhrId = {1}.EhrId AND {0}.ObjectUid = {1}.ObjectUid AND {0}.Kind = 3)";

    [Fact]
    public void GivenAWholeComposition_WhenCompiling_ThenTheLatestVersionDocumentIsSelected()
    {
        CompiledAqlQuery compiled = Compile("SELECT c" + FromC);

        compiled.Sql.ShouldStartWith(
            "SELECT CASE WHEN n3.ParentOrdinal IS NULL THEN v4.DataJson ELSE n3.JsonFragment END AS v0, "
            + "CASE WHEN n3.Ordinal IS NULL THEN NULL ELSE 5 END AS t0 FROM ");
        compiled.Sql.ShouldContain(
            "INNER JOIN dbo.ObjectVersion AS v4 ON v4.TenantId = @tenantId AND v4.EhrId = n3.EhrId AND v4.ObjectUid = n3.ObjectUid "
            + "AND v4.TrunkVersion = n3.TrunkVersion AND v4.IsLatest = 1 AND v4.DataJson IS NOT NULL");
        Kinds(compiled).ShouldBe([CanonicalObject]);
        compiled.Columns.ShouldHaveSingleItem().Path.ShouldBeNull();
    }

    [Fact]
    public void GivenAWholeCompositionUnderAVersion_WhenCompiling_ThenItIsThatVersionsOwnDocument()
    {
        string sql = Compile("SELECT v/uid/value, c FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c").Sql;

        sql.ShouldContain("CASE WHEN n4.ParentOrdinal IS NULL THEN v3.DataJson ELSE n4.JsonFragment END AS v1, ");
        sql.ShouldContain("n4.TrunkVersion = v3.TrunkVersion");
        sql.ShouldNotContain("v3.IsLatest");
    }

    [Theory]
    [InlineData("SELECT o" + FromO, "SELECT n4.JsonFragment AS v0, CASE WHEN n4.Ordinal IS NULL THEN NULL ELSE 5 END AS t0 FROM ")]
    [InlineData("SELECT o/data[at0001]" + FromO, "SELECT k6.JsonFragment AS v0, CASE WHEN k6.Ordinal IS NULL THEN NULL ELSE 5 END AS t0 FROM ")]
    [InlineData("SELECT o/data" + FromO, "SELECT a6.v AS v0, a6.t AS t0 FROM ")]
    [InlineData("SELECT o/protocol" + FromO, "SELECT a6.v AS v0, a6.t AS t0 FROM ")]
    public void GivenAContainedLocatable_WhenCompiling_ThenItsStoredFragmentIsSelected(string aql, string select)
    {
        CompiledAqlQuery compiled = Compile(aql);

        compiled.Sql.ShouldStartWith(select);
        Kinds(compiled).ShouldBe([CanonicalObject]);
    }

    [Theory]
    [InlineData("SELECT s FROM EHR e CONTAINS EHR_STATUS s")]
    [InlineData("SELECT s FROM EHR_STATUS s")]
    [InlineData("SELECT e/ehr_status FROM EHR e")]
    public void GivenTheWholeCurrentStatus_WhenCompiling_ThenTheGatingRowsDocumentIsSelected(string aql)
    {
        CompiledAqlQuery compiled = Compile(aql);

        compiled.Sql.ShouldStartWith("SELECT s2.DataJson AS v0, CASE WHEN s2.TrunkVersion IS NOT NULL THEN 5 END AS t0 FROM ");
        Regex.Count(compiled.Sql, @"dbo\.ObjectVersion\b").ShouldBe(1);
        Kinds(compiled).ShouldBe([CanonicalObject]);
    }

    [Fact]
    public void GivenAWholeStatusUnderAVersion_WhenCompiling_ThenThatVersionsDocumentIsSelected() =>
        Compile("SELECT s FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS EHR_STATUS s").Sql
            .ShouldStartWith("SELECT h4.DataJson AS v0, CASE WHEN h4.TrunkVersion IS NOT NULL THEN 5 END AS t0 FROM ");

    [Theory]
    [InlineData("s/subject", "$", "subject")]
    [InlineData("s/other_details", "$", "other_details")]
    [InlineData("s/uid", "$", "uid")]
    [InlineData("s/name", "$", "name")]
    [InlineData("s/subject/external_ref/id", "$.subject.external_ref", "id")]
    [InlineData("f/details", "$", "details")]
    [InlineData("f/name", "$", "name")]
    public void GivenAnObjectInsideADocument_WhenCompiling_ThenItIsReadByBoundKeys(string path, string parent, string key)
    {
        string from = path[0] == 's' ? "EHR_STATUS s" : "FOLDER f";
        CompiledAqlQuery compiled = Compile($"SELECT {path} FROM EHR e CONTAINS {from}");

        Kinds(compiled).ShouldBe([CanonicalObject]);
        compiled.Sql.ShouldMatch(@"^SELECT (a\d+)\.v AS v0, \1\.t AS t0 FROM ");
        compiled.Sql.ShouldContain("FROM OPENJSON(" + (path[0] == 's' ? "s2" : "h3") + ".DataJson, ");
        compiled.Parameters.Select(p => p.Value).ShouldContain(parent);
        compiled.Parameters.Select(p => p.Value).ShouldContain(key);
        compiled.Columns.ShouldHaveSingleItem().Path.ShouldBe(path[1..]);
    }

    [Fact]
    public void GivenTheEhrIdObject_WhenCompiling_ThenTheStoredIdIsWrappedAsAHierObjectId()
    {
        CompiledAqlQuery compiled = Compile("SELECT e/ehr_id FROM EHR e");

        compiled.Sql.ShouldStartWith(
            """SELECT CONCAT(N'{"_type":"HIER_OBJECT_ID","value":"', LOWER(CONVERT(nvarchar(36), e1.EhrId)), N'"}') AS v0, CASE WHEN e1.EhrId IS NOT NULL THEN 5 END AS t0 FROM """);
        Kinds(compiled).ShouldBe([CanonicalObject]);
    }

    [Fact]
    public void GivenTheSystemIdObject_WhenCompiling_ThenTheStoredTextIsJsonEscaped()
    {
        CompiledAqlQuery compiled = Compile("SELECT e/system_id FROM EHR e");

        compiled.Sql.ShouldStartWith(
            """SELECT CONCAT(N'{"_type":"HIER_OBJECT_ID","value":"', STRING_ESCAPE(e1.SystemId, 'json'), N'"}') AS v0, CASE WHEN e1.SystemId IS NOT NULL THEN 5 END AS t0 FROM """);
        Kinds(compiled).ShouldBe([CanonicalObject]);
    }

    [Fact]
    public void GivenAWholeFolder_WhenCompiling_ThenTheLatestDirectoryVersionOfTheSameEhrIsSelected()
    {
        CompiledAqlQuery compiled = Compile("SELECT f FROM EHR e CONTAINS FOLDER f");

        compiled.Sql.ShouldStartWith("SELECT h3.DataJson AS v0, CASE WHEN h3.TrunkVersion IS NOT NULL THEN 5 END AS t0 FROM ");
        compiled.Sql.ShouldContain(
            " INNER JOIN dbo.ObjectVersion AS h3 ON h3.TenantId = @tenantId AND h3.EhrId = e1.EhrId AND h3.IsLatest = 1 AND h3.DataJson IS NOT NULL AND "
            + Format(FolderKind, "o4", "h3"));
        compiled.Sql.ShouldContain("JSON_VALUE(s2.DataJson, '$.is_queryable') = 'true'");
        Kinds(compiled).ShouldBe([CanonicalObject]);
    }

    [Fact]
    public void GivenAFolderUnderAVersion_WhenCompiling_ThenItIsThatVersionsOwnRow()
    {
        string sql = Compile("SELECT v/uid/value, f FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS FOLDER f").Sql;

        sql.ShouldContain(
            " INNER JOIN dbo.ObjectVersion AS h4 ON h4.TenantId = @tenantId AND h4.EhrId = v3.EhrId AND h4.ObjectUid = v3.ObjectUid "
            + "AND h4.TrunkVersion = v3.TrunkVersion AND h4.DataJson IS NOT NULL AND " + Format(FolderKind, "o5", "h4"));
        sql.ShouldNotContain("IsLatest = 1 AND h4");
        sql.ShouldNotContain("v3.IsLatest");
    }

    [Fact]
    public void GivenAnAnonymousFolder_WhenCompiling_ThenItIsAScopedWitness()
    {
        Compile("SELECT e/ehr_id/value FROM EHR e CONTAINS FOLDER").Sql.ShouldContain(
            "EXISTS (SELECT 1 FROM dbo.ObjectVersion AS h3 WHERE h3.TenantId = @tenantId AND h3.EhrId = e1.EhrId AND h3.IsLatest = 1 AND h3.DataJson IS NOT NULL AND "
            + Format(FolderKind, "o4", "h3") + ")");
        Compile("SELECT v/uid/value FROM EHR e CONTAINS VERSION v CONTAINS FOLDER").Sql.ShouldContain(
            "(v3.DataJson IS NOT NULL AND " + Format(FolderKind, "o4", "v3") + ")");
    }

    [Fact]
    public void GivenFolderScalars_WhenCompiling_ThenTheUidIsTheStoredVersionAndTheRestIsReadFromTheDocument()
    {
        CompiledAqlQuery compiled = Compile("SELECT f/uid/value, f/name/value FROM EHR e CONTAINS FOLDER f ORDER BY f/name/value");

        compiled.Sql.ShouldStartWith("SELECT h3.VersionUid AS v0, CASE WHEN h3.VersionUid IS NOT NULL THEN 1 END AS t0, ");
        compiled.Sql.ShouldContain("OPENJSON(h3.DataJson, ");
        Kinds(compiled).ShouldBe([Scalar, Scalar]);
    }

    [Theory]
    [InlineData("SELECT f/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS FOLDER f", "A FOLDER may only be contained directly by EHR or VERSION")]
    [InlineData("SELECT f FROM EHR e CONTAINS VERSIONED_OBJECT o CONTAINS FOLDER f", "FOLDER")]
    [InlineData("SELECT f FROM EHR e CONTAINS FOLDER f CONTAINS COMPOSITION c", "A FOLDER contains nothing stored as queryable nodes")]
    [InlineData("SELECT f FROM EHR e CONTAINS FOLDER f[openEHR-EHR-FOLDER.generic.v1]", "archetype")]
    [InlineData("SELECT f FROM EHR e CONTAINS FOLDER f[name/value='zq-secret']", "A predicate on FOLDER")]
    [InlineData("SELECT f/folders FROM EHR e CONTAINS FOLDER f", "bare object")]
    [InlineData("SELECT f/folders/name/value FROM EHR e CONTAINS FOLDER f", "is not lowered to SQL")]
    [InlineData("SELECT f/bogus FROM EHR e CONTAINS FOLDER f", "is not lowered to SQL")]
    [InlineData("SELECT f/folders[at0001] FROM EHR e CONTAINS FOLDER f", "has a predicate")]
    [InlineData("SELECT f/folders[at0001 and name/value='zq-secret'] FROM EHR e CONTAINS FOLDER f", "has a predicate")]
    public void GivenAFolderShapeOutsideTheSubset_WhenCompiling_ThenItIsRefusedByName(string aql, string named)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(aql));

        error.Message.ShouldContain(named);
        error.Message.ShouldNotContain("zq-secret");
    }

    // DV_QUANTITY's accuracy is a Real and a DV_DATE's a DV_DURATION: a value that may be a primitive is not an object.
    [Fact]
    public void GivenAnAttributeThatMayBePrimitive_WhenCompiling_ThenItIsNotReadAsAnObject()
    {
        Kinds(Compile("SELECT " + Mixed + FromF)).ShouldBe([Scalar]);
        Should.Throw<AqlNotSupportedException>(() => Compile("SELECT s/other_details/item/value/accuracy FROM EHR_STATUS s"))
            .Message.ShouldContain("is not lowered to SQL");
    }

    // It is not proven to be a scalar either, so an operation that needs one would run on the JSON of a DV_DURATION.
    [Theory]
    [InlineData("SELECT DISTINCT " + Mixed + FromF, AqlFeature.SelectDistinct)]
    [InlineData("SELECT DISTINCT f/name/value, " + Mixed + FromF, AqlFeature.SelectDistinct)]
    [InlineData("SELECT f/name/value" + FromF + " ORDER BY " + Mixed, AqlFeature.OrderBy)]
    [InlineData("SELECT DISTINCT f/name/value" + FromF + " ORDER BY " + Mixed, AqlFeature.OrderBy)]
    [InlineData("SELECT f/name/value" + FromF + " WHERE " + Mixed + " > 5", AqlFeature.Comparison)]
    [InlineData("SELECT f/name/value" + FromF + " WHERE NOT " + Mixed + " = 'zq-secret'", AqlFeature.Comparison)]
    [InlineData("SELECT f/name/value" + FromF + " WHERE " + Mixed + " LIKE 'zq-secret*'", AqlFeature.Like)]
    [InlineData("SELECT f/name/value" + FromF + " WHERE " + Mixed + " matches {'zq-secret', 5}", AqlFeature.MatchesValues)]
    [InlineData("SELECT f/name/value" + FromF + " WHERE LENGTH('zq-secret') = " + Mixed, AqlFeature.FunctionComparison)]
    [InlineData("SELECT LENGTH(" + Mixed + ")" + FromF, AqlFeature.StringFunction)]
    [InlineData("SELECT ABS(" + Mixed + ")" + FromF, AqlFeature.NumericFunction)]
    [InlineData("SELECT MIN(" + Mixed + ")" + FromF, AqlFeature.Min)]
    [InlineData("SELECT MAX(" + Mixed + ")" + FromF, AqlFeature.Max)]
    [InlineData("SELECT SUM(" + Mixed + ")" + FromF, AqlFeature.Sum)]
    [InlineData("SELECT AVG(" + Mixed + ")" + FromF, AqlFeature.Avg)]
    [InlineData("SELECT COUNT(DISTINCT " + Mixed + ")" + FromF, AqlFeature.CountDistinct)]
    public void GivenAValueThatMayBeAnObjectAsAnOperand_WhenCompiling_ThenTheRefusalNamesTheFeature(string aql, AqlFeature feature)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(aql));

        error.Feature.ShouldBe(feature, error.Message);
        error.Message.ShouldContain("bare object");
        error.Message.ShouldNotContain("zq-secret");
    }

    [Fact]
    public void GivenAValueThatMayBeAnObject_WhenTestingPresence_ThenItIsCountedAndTestedByItsTypeCode()
    {
        Compile("SELECT COUNT(" + Mixed + ")" + FromF).Sql
            .ShouldMatch(@"^SELECT COUNT_BIG\(CASE WHEN (a\d+)\.t IS NOT NULL AND \1\.t <> 0 THEN 1 END\) FROM ");
        Compile("SELECT f/name/value" + FromF + " WHERE EXISTS " + Mixed).Sql
            .ShouldMatch(@"\(CASE WHEN (a\d+)\.t IS NOT NULL AND \1\.t <> 0 THEN 1 ELSE 0 END = 1\)");
    }

    // A value certain to be a primitive stays an operand inside a directory, and a node's data value path keeps the
    // reading it had before whole objects were supported, even where its type is as uncertain.
    [Theory]
    [InlineData("f/details/item/value/magnitude", FromF)]
    [InlineData(Item + "/value/accuracy", FromO)]
    public void GivenAScalarReading_WhenUsedAsAnOperand_ThenItStillCompiles(string path, string from)
    {
        Compile("SELECT DISTINCT " + path + from + " ORDER BY " + path).Sql.ShouldContain(" GROUP BY ");
        Compile("SELECT " + path + from + " WHERE " + path + " > 5 ORDER BY " + path).Sql.ShouldContain(".t = 2 AND ");
        Compile("SELECT MAX(" + path + "), COUNT(DISTINCT " + path + ")" + from).Sql.ShouldContain("COUNT_BIG(DISTINCT ");
    }

    [Fact]
    public void GivenRepeatedAndMixedColumns_WhenCompiling_ThenEachCellKeepsItsOwnTwoColumnsAndKind()
    {
        CompiledAqlQuery compiled = Compile("SELECT o AS a, c/name/value, o, 7, c, " + Item + "/value" + FromO);

        Kinds(compiled).ShouldBe([CanonicalObject, Scalar, CanonicalObject, nameof(AqlProjectionKind.Literal), CanonicalObject, Scalar]);
        compiled.Columns.Select(c => c.Name).ShouldBe(["a", "#1", "#2", "#3", "#4", "#5"]);
        compiled.Sql.ShouldContain("SELECT n4.JsonFragment AS v0, ");
        compiled.Sql.ShouldContain(" n4.JsonFragment AS v2, ");
        compiled.Sql.ShouldContain(" AS l3, CASE WHEN n3.ParentOrdinal IS NULL THEN v5.DataJson ELSE n3.JsonFragment END AS v3, ");
    }

    [Theory]
    [InlineData("SELECT c" + FromC + " ORDER BY c/name/value DESC")]
    [InlineData("SELECT TOP 2 BACKWARD c" + FromC + " ORDER BY c/name/value")]
    public void GivenAScalarOrder_WhenSelectingAnObject_ThenOnlyTheScalarOrdersTheRows(string aql)
    {
        string sql = Compile(aql).Sql;

        sql.ShouldContain("v4.DataJson ELSE n3.JsonFragment END AS v0");
        string order = sql[sql.IndexOf("ORDER BY", StringComparison.Ordinal)..];
        order[..order.IndexOf("n3.Ordinal", StringComparison.Ordinal)].ShouldNotContain("Json");
    }

    // #39: a string parameter naming the archetype is bound exactly like the literal, and the EHR object is returned.
    [Fact]
    public void GivenAnArchetypeParameter_WhenSelectingAnEhrObject_ThenItCompilesLikeTheLiteral()
    {
        const string Statement = "SELECT e/ehr_id FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[{0}]";

        CompiledAqlQuery bound = AqlSqlCompiler.Compile(
            Parse(Format(Statement, "$archetype")),
            new Dictionary<string, object?> { ["archetype"] = BloodPressure }, tenantId: 1, skip: 0, take: 100);
        CompiledAqlQuery literal = Compile(Format(Statement, BloodPressure));

        bound.Sql.ShouldBe(literal.Sql);
        bound.Parameters.Select(p => p.Value).ShouldBe(literal.Parameters.Select(p => p.Value));
        bound.Parameters.Select(p => p.Value).ShouldContain(BloodPressure);
        bound.Sql.ShouldNotContain("openEHR-EHR");
        Kinds(bound).ShouldBe([CanonicalObject]);
    }

    [Fact]
    public void GivenAnEhrNamedById_WhenSelectingObjects_ThenEveryRowSourceStaysInThatTenantAndEhr()
    {
        CompiledAqlQuery compiled = Compile(
            "SELECT c, f, x FROM EHR e[ehr_id/value='6f1f6a51-2a43-4d0e-9a39-1b2c3d4e5f60'] CONTAINS (FOLDER f AND COMPOSITION c CONTAINS ENTRY x)");
        string ehr = compiled.Parameters.Single(p => p.SqlDbType == System.Data.SqlDbType.UniqueIdentifier).ParameterName;

        string[] rows = [.. Regex.Matches(compiled.Sql, @"dbo\.(?:Node|ObjectVersion|VersionedObject) AS (\w+)").Select(m => m.Groups[1].Value)];
        rows.Length.ShouldBe(6);
        foreach (string row in rows)
        {
            compiled.Sql.ShouldContain($"{row}.TenantId = @tenantId AND {row}.EhrId = {ehr}");
        }
    }

    [Theory]
    [InlineData("SELECT DISTINCT o" + FromO, AqlFeature.SelectDistinct)]
    [InlineData("SELECT DISTINCT o/data" + FromO, AqlFeature.SelectDistinct)]
    [InlineData("SELECT DISTINCT e/ehr_status FROM EHR e", AqlFeature.SelectDistinct)]
    [InlineData("SELECT DISTINCT e/ehr_id FROM EHR e", AqlFeature.SelectDistinct)]
    [InlineData("SELECT DISTINCT f FROM EHR e CONTAINS FOLDER f", AqlFeature.SelectDistinct)]
    [InlineData("SELECT o" + FromO + " ORDER BY o", AqlFeature.OrderBy)]
    [InlineData("SELECT o" + FromO + " ORDER BY o/data", AqlFeature.OrderBy)]
    [InlineData("SELECT DISTINCT c/name/value" + FromC + " ORDER BY c", AqlFeature.OrderBy)]
    [InlineData("SELECT e/ehr_id/value FROM EHR e ORDER BY e/system_id", AqlFeature.OrderBy)]
    [InlineData("SELECT s/name/value FROM EHR_STATUS s ORDER BY s/subject", AqlFeature.OrderBy)]
    [InlineData("SELECT o" + FromO + " WHERE o = 'zq-secret'", AqlFeature.Comparison)]
    [InlineData("SELECT o" + FromO + " WHERE o/data[at0001] != 'zq-secret'", AqlFeature.Comparison)]
    [InlineData("SELECT o" + FromO + " WHERE NOT o/data = 'zq-secret'", AqlFeature.Comparison)]
    [InlineData("SELECT e/ehr_id FROM EHR e WHERE e/ehr_id = 'zq-secret'", AqlFeature.Comparison)]
    [InlineData("SELECT s FROM EHR_STATUS s WHERE s/subject = 'zq-secret'", AqlFeature.Comparison)]
    [InlineData("SELECT o" + FromO + " WHERE o LIKE 'zq-secret*'", AqlFeature.Like)]
    [InlineData("SELECT o" + FromO + " WHERE o matches {'zq-secret', 'b'}", AqlFeature.MatchesValues)]
    [InlineData("SELECT o" + FromO + " WHERE LENGTH(c/name/value) > 1 AND CONCAT('zq-secret', 'b') = o", AqlFeature.FunctionComparison)]
    [InlineData("SELECT o" + FromO + " WHERE NOW() = o", AqlFeature.FunctionComparison)]
    [InlineData("SELECT o" + FromO + " WHERE LENGTH(o) = 1", AqlFeature.StringFunction)]
    [InlineData("SELECT LENGTH(o)" + FromO, AqlFeature.StringFunction)]
    [InlineData("SELECT CONCAT('zq-secret', ABS(e/ehr_id)) FROM EHR e", AqlFeature.NumericFunction)]
    [InlineData("SELECT ABS(o)" + FromO, AqlFeature.NumericFunction)]
    [InlineData("SELECT MIN(o)" + FromO, AqlFeature.Min)]
    [InlineData("SELECT MAX(" + Item + ")" + FromO, AqlFeature.Max)]
    [InlineData("SELECT SUM(o/data)" + FromO, AqlFeature.Sum)]
    [InlineData("SELECT AVG(s) FROM EHR_STATUS s", AqlFeature.Avg)]
    [InlineData("SELECT COUNT(DISTINCT o/data)" + FromO, AqlFeature.CountDistinct)]
    [InlineData("SELECT COUNT(DISTINCT s) FROM EHR_STATUS s", AqlFeature.CountDistinct)]
    [InlineData("SELECT COUNT(c/content)" + FromC, AqlFeature.CountPath)]
    [InlineData("SELECT COUNT(DISTINCT c/content)" + FromC, AqlFeature.CountDistinct)]
    [InlineData("SELECT c/content" + FromC, AqlFeature.PathColumn)]
    public void GivenAnObjectAsAnOperand_WhenCompiling_ThenTheRefusalNamesTheFeatureAndEchoesNoValue(string aql, AqlFeature feature)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(aql));

        error.Feature.ShouldBe(feature, error.Message);
        error.Message.ShouldContain("bare object");
        error.Message.ShouldNotContain("zq-secret");
    }

    // A node id predicate is written by the caller, so the refusal names the attribute and never the predicate.
    [Theory]
    [InlineData("SELECT DISTINCT {0}" + FromO, AqlFeature.SelectDistinct)]
    [InlineData("SELECT o" + FromO + " ORDER BY {0}", AqlFeature.OrderBy)]
    [InlineData("SELECT o" + FromO + " WHERE {0} = 'x'", AqlFeature.Comparison)]
    [InlineData("SELECT o" + FromO + " WHERE {0} LIKE 'x*'", AqlFeature.Like)]
    [InlineData("SELECT o" + FromO + " WHERE NOW() = {0}", AqlFeature.FunctionComparison)]
    [InlineData("SELECT LENGTH({0})" + FromO, AqlFeature.StringFunction)]
    [InlineData("SELECT MIN({0})" + FromO, AqlFeature.Min)]
    [InlineData("SELECT SUM({0})" + FromO, AqlFeature.Sum)]
    public void GivenAPredicatedObjectAsAnOperand_WhenCompiling_ThenTheRefusalNamesTheAttributeAndNotThePredicate(string aql, AqlFeature feature) =>
        ShouldNameTheAttributeOnly(Format(aql, "o/data[openEHR-EHR-ITEM_TREE.zq_secret.v1]"), feature, "'data'");

    [Theory]
    [InlineData("SELECT {0}" + FromO, AqlFeature.PathColumn)]
    [InlineData("SELECT COUNT({0})" + FromO, AqlFeature.CountPath)]
    [InlineData("SELECT COUNT(DISTINCT {0})" + FromO, AqlFeature.CountDistinct)]
    public void GivenARepeatedAttributeBelowAPredicate_WhenCompiling_ThenTheRefusalNamesTheAttributeAndNotThePredicate(string aql, AqlFeature feature) =>
        ShouldNameTheAttributeOnly(Format(aql, "o/data[openEHR-EHR-HISTORY.zq_secret.v1]/events"), feature, "'events'");

    private static void ShouldNameTheAttributeOnly(string aql, AqlFeature feature, string attribute)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(aql));

        error.Feature.ShouldBe(feature, error.Message);
        error.Message.ShouldNotContain("zq_secret");
        error.Message.ShouldContain("bare object");
        error.Message.ShouldContain(attribute);
        error.Message.ShouldNotContain("[");
    }

    // A predicate on anything but a node id is refused before the operation is.
    [Theory]
    [InlineData("SELECT DISTINCT o/data[at0001 and name/value='zq-secret']" + FromO)]
    [InlineData("SELECT o" + FromO + " WHERE o/data[at0001 and name/value='zq-secret'] = 'x'")]
    public void GivenAValueInsideAnObjectPath_WhenCompiling_ThenTheRefusalNamesTheAttributeAndEchoesNoValue(string aql)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(aql));

        error.Message.ShouldContain("The predicate on 'data' is not supported");
        error.Message.ShouldNotContain("zq-secret");
    }

    [Theory]
    [InlineData("SELECT e FROM EHR e", AqlFeature.EhrMetadataPath, "EHR")]
    [InlineData("SELECT v FROM EHR e CONTAINS VERSION v", AqlFeature.Version, "VERSION")]
    [InlineData("SELECT o FROM EHR e CONTAINS VERSIONED_OBJECT o", AqlFeature.VersionedObject, "VERSIONED_OBJECT")]
    public void GivenAnObjectTheStoreDoesNotHoldWhole_WhenCompiling_ThenTheRefusalNamesItsFeature(string aql, AqlFeature feature, string named)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(aql));

        error.Feature.ShouldBe(feature);
        error.Message.ShouldContain(named);
    }

    [Theory]
    [InlineData("SELECT COUNT(s) FROM EHR_STATUS s", "s2.TrunkVersion")]
    [InlineData("SELECT COUNT(f) FROM EHR e CONTAINS FOLDER f", "h3.TrunkVersion")]
    [InlineData("SELECT COUNT(e/ehr_id) FROM EHR e", "e1.EhrId")]
    public void GivenACountedObject_WhenCompiling_ThenItCountsPresenceWithoutReadingTheDocument(string aql, string present)
    {
        CompiledAqlQuery compiled = Compile(aql);

        compiled.Sql.ShouldStartWith(
            $"SELECT COUNT_BIG(CASE WHEN CASE WHEN {present} IS NOT NULL THEN 5 END IS NOT NULL AND CASE WHEN {present} IS NOT NULL THEN 5 END <> 0 THEN 1 END) FROM ");
        Kinds(compiled).ShouldBe([nameof(AqlProjectionKind.Count)]);
    }

    [Fact]
    public void GivenDistinctNodes_WhenCounting_ThenTheyAreCountedByIdentityNotByDocument()
    {
        string sql = Compile("SELECT COUNT(DISTINCT c)" + FromC).Sql;

        sql.ShouldContain("CONCAT(n3.EhrId, N'/', n3.ObjectUid, N'/', n3.TrunkVersion, N'/', n3.Ordinal)");
        sql[..sql.IndexOf(" FROM ", StringComparison.Ordinal)].ShouldNotContain("Json");
    }

    [Theory]
    [InlineData("SELECT c/composer, c/context, c/name" + FromC)]
    [InlineData("SELECT " + Item + "/value" + FromO)]
    [InlineData("SELECT v/commit_audit/committer, e/time_created FROM EHR e CONTAINS VERSION v")]
    public void GivenAnObjectBearingPathSupportedBefore_WhenCompiling_ThenItKeepsTheScalarEncoding(string aql) =>
        Kinds(Compile(aql)).ShouldAllBe(kind => kind == Scalar);

    private static string[] Kinds(CompiledAqlQuery compiled) => [.. compiled.Projections.Select(p => p.Kind.ToString())];

    private static string Format(string template, params string[] values) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, template, values);

    private static CompiledAqlQuery Compile(string aql) =>
        AqlSqlCompiler.Compile(Parse(aql), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);
}
