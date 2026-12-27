// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// An abstract class expression matches every concrete RM type of its family, as one bound <c>IN</c> over the stored
/// type of a single joined or witnessed node, so it adds neither rows nor sources over a concrete class. Its paths are
/// typed by the family: an attribute any member has is accepted.
/// </summary>
public sealed class AqlSqlCompilerAbstractContainmentTests
{
    private static readonly string[] CareEntries = ["ACTION", "EVALUATION", "INSTRUCTION", "OBSERVATION"];

    [Theory]
    [InlineData("CARE_ENTRY", "ACTION,EVALUATION,INSTRUCTION,OBSERVATION")]
    [InlineData("ENTRY", "ACTION,ADMIN_ENTRY,EVALUATION,INSTRUCTION,OBSERVATION")]
    [InlineData("EVENT", "INTERVAL_EVENT,POINT_EVENT")]
    [InlineData("ITEM_STRUCTURE", "ITEM_LIST,ITEM_SINGLE,ITEM_TABLE,ITEM_TREE")]
    [InlineData("CONTENT_ITEM", "ACTION,ADMIN_ENTRY,CITATION,EVALUATION,GENERIC_ENTRY,INSTRUCTION,OBSERVATION,SECTION,VIEW_SECTION")]
    public void GivenAnAbstractClass_WhenCompiling_ThenItsConcreteFamilyIsOneBoundPredicate(string type, string family)
    {
        CompiledAqlQuery compiled = Compile($"SELECT x FROM EHR e CONTAINS COMPOSITION c CONTAINS {type} x");

        Family(compiled, "n4").Order(StringComparer.Ordinal).ShouldBe(family.Split(','));
        Regex.Count(compiled.Sql, @"dbo\.Node\b").ShouldBe(2);
        compiled.Sql.ShouldNotContain("UNION");
        compiled.Sql.ShouldNotContain("OBSERVATION");
        compiled.Sql.ShouldStartWith("SELECT n4.JsonFragment AS v0, ");
    }

    [Fact]
    public void GivenAnAnonymousAbstractClass_WhenCompiling_ThenTheWitnessMatchesTheFamilyInTheSameVersion()
    {
        CompiledAqlQuery compiled = Compile("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS CARE_ENTRY");

        Family(compiled, "x5").Order(StringComparer.Ordinal).ShouldBe(CareEntries);
        compiled.Sql.ShouldContain("EXISTS (SELECT 1 FROM dbo.Node AS x5 WHERE x5.RmType IN (");
        compiled.Sql.ShouldContain("x5.TenantId = @tenantId AND x5.EhrId = n3.EhrId AND x5.ObjectUid = n3.ObjectUid AND x5.TrunkVersion = n3.TrunkVersion");
    }

    [Fact]
    public void GivenAnAnonymousAbstractClassAboveANamedOne_WhenCompiling_ThenTheWitnessChainMatchesTheFamily()
    {
        CompiledAqlQuery compiled = Compile("SELECT x FROM EHR e CONTAINS COMPOSITION c CONTAINS CARE_ENTRY CONTAINS ELEMENT x");

        string witness = Regex.Match(compiled.Sql, @"dbo\.Node AS (w\d+)").Groups[1].Value;
        Family(compiled, witness).Order(StringComparer.Ordinal).ShouldBe(CareEntries);
    }

    [Fact]
    public void GivenAnAbstractClassUnderEhrAndVersion_WhenCompiling_ThenVersionAndVisibilityRulesHold()
    {
        string latest = Compile("SELECT x FROM EHR e CONTAINS ENTRY x").Sql;
        string history = Compile("SELECT x FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS ENTRY x").Sql;

        latest.ShouldContain("n3.TenantId = @tenantId AND n3.EhrId = e1.EhrId");
        latest.ShouldContain("v4.IsLatest = 1 AND v4.DataJson IS NOT NULL");
        history.ShouldContain("n4.TrunkVersion = v3.TrunkVersion");
        history.ShouldNotContain("v3.IsLatest");
    }

    [Fact]
    public void GivenAnArchetypeOnAnAbstractClass_WhenCompiling_ThenBothTestsApply()
    {
        CompiledAqlQuery compiled = Compile($"SELECT x FROM EHR e CONTAINS COMPOSITION c CONTAINS ENTRY x[{BloodPressure}]");

        compiled.Sql.ShouldMatch(@"n4\.RmType IN \([^)]+\) AND n4\.ArchetypeNodeId = @p\d+ ");
        compiled.Parameters.Select(p => p.Value).ShouldContain(BloodPressure);
    }

    [Theory]
    [InlineData("SELECT x/data[at0001]/events[at0006]/time/value FROM EHR e CONTAINS COMPOSITION c CONTAINS CARE_ENTRY x")]
    [InlineData("SELECT x/activities[at0001]/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS ENTRY x")]
    [InlineData("SELECT x/data[at0003]/items[at0004]/value/magnitude, x/time/value, x/width FROM EHR e CONTAINS COMPOSITION c CONTAINS EVENT x")]
    public void GivenAnAttributeOnlySomeMembersHave_WhenCompiling_ThenThePathIsAccepted(string aql) =>
        Should.NotThrow(() => Compile(aql));

    [Theory]
    [InlineData("SELECT x/bogus FROM EHR e CONTAINS COMPOSITION c CONTAINS ENTRY x", "bogus")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS DATA_VALUE x", "DATA_VALUE is not stored as queryable nodes")]
    [InlineData("SELECT x/name/value FROM EHR e CONTAINS LOCATABLE x", "LOCATABLE")]
    [InlineData("SELECT x/name/value FROM EHR e CONTAINS VERSION v CONTAINS LOCATABLE x", "LOCATABLE")]
    [InlineData("SELECT x/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS ENTRY x[name/value='zq-secret']", "standard predicate on ENTRY")]
    public void GivenAnAbstractShapeTheNodesCannotAnswer_WhenCompiling_ThenItIsRefusedByName(string aql, string named)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(aql));

        error.Message.ShouldContain(named);
        error.Message.ShouldNotContain("zq-secret");
    }

    [Fact]
    public void GivenLocatableInsideAComposition_WhenCompiling_ThenOnlyTypesStoredAsNodesAreNamed()
    {
        string[] family = Family(Compile("SELECT COUNT(x) FROM EHR e CONTAINS COMPOSITION c CONTAINS LOCATABLE x"), "n4");

        family.ShouldContain("ELEMENT");
        family.ShouldContain("HISTORY");
        family.ShouldNotContain("EHR_STATUS");
        family.ShouldNotContain("FOLDER");
        family.ShouldBeUnique();
    }

    // An empty family would be the syntax error "IN ()", so every abstract class the compiler admits needs a member.
    [Fact]
    public void GivenEveryAbstractLocatable_WhenCompiling_ThenItsFamilyIsNeverEmpty()
    {
        string[] types = [.. RmTypeRegistry.All.Where(t => t.IsAbstract && t.Conforms("LOCATABLE")).Select(t => t.RmGenericName).Distinct()];

        types.ShouldContain("DATA_STRUCTURE");
        foreach (string type in types)
        {
            Family(Compile($"SELECT x FROM EHR e CONTAINS COMPOSITION c CONTAINS {type} x"), "n4").ShouldNotBeEmpty(type);
        }
    }

    [Fact]
    public void GivenAConcreteClass_WhenCompiling_ThenItStaysAnEquality() =>
        Compile("SELECT x/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION x").Sql.ShouldMatch(@"n4\.RmType = @p\d+");

    private static string[] Family(CompiledAqlQuery compiled, string alias)
    {
        Match test = Regex.Match(compiled.Sql, Regex.Escape(alias) + @"\.RmType IN \(([^)]+)\)");
        test.Success.ShouldBeTrue(compiled.Sql);
        Dictionary<string, object?> values = compiled.Parameters.ToDictionary(p => p.ParameterName, p => (object?)p.Value);
        return [.. test.Groups[1].Value.Split(", ").Select(name => (string)values[name]!)];
    }

    private static CompiledAqlQuery Compile(string aql) =>
        AqlSqlCompiler.Compile(Parse(aql), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);
}
