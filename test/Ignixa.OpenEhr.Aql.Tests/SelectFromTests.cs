// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

public class SelectFromTests
{
    private const string BloodPressureQuery = """
        SELECT e/ehr_id/value AS patient, c/context/start_time/value AS started,
               o/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude AS systolic
        FROM EHR e[ehr_id/value=$ehrId]
          CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1]
            CONTAINS OBSERVATION o[openEHR-EHR-OBSERVATION.blood_pressure.v1]
        """;

    [Fact]
    public void GivenMinimalQuery_WhenParsed_ThenSelectsBareVariableFromSingleClass()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM COMPOSITION c");

        AqlColumn column = query.Select.Columns.ShouldHaveSingleItem();
        AqlIdentifiedPath path = column.Expression.ShouldBeOfType<AqlIdentifiedPath>();
        path.Variable.ShouldBe("c");
        path.Predicate.ShouldBeNull();
        path.Path.ShouldBeNull();
        column.Alias.ShouldBeNull();
        query.Select.Distinct.ShouldBeFalse();
        query.From.RmType.ShouldBe("COMPOSITION");
        query.From.Variable.ShouldBe("c");
        query.From.Contains.ShouldBeNull();
        query.Where.ShouldBeNull();
        query.OrderBy.ShouldBeEmpty();
        query.Limit.ShouldBeNull();
        query.Offset.ShouldBeNull();
    }

    [Fact]
    public void GivenLowerCaseKeywordsAndClass_WhenParsed_ThenKeywordsMatchAndRmTypeIsUpperCase()
    {
        AqlQuery query = Aql.Parse("select distinct Comp from composition Comp");

        query.Select.Distinct.ShouldBeTrue();
        query.From.RmType.ShouldBe("COMPOSITION");
        query.From.Variable.ShouldBe("Comp");
    }

    [Fact]
    public void GivenBloodPressureQuery_WhenParsed_ThenColumnsRenderCanonicalPathsWithAliases()
    {
        AqlQuery query = Aql.Parse(BloodPressureQuery);

        query.Select.Columns.Select(c => c.ToString()).ShouldBe(
        [
            "e/ehr_id/value AS patient",
            "c/context/start_time/value AS started",
            "o/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude AS systolic",
        ]);
    }

    [Fact]
    public void GivenBloodPressureQuery_WhenParsed_ThenFromIsEhrContainingCompositionContainingObservation()
    {
        AqlQuery query = Aql.Parse(BloodPressureQuery);

        query.From.ToString().ShouldBe(
            "EHR e[ehr_id/value=$ehrId] CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1] " +
            "CONTAINS OBSERVATION o[openEHR-EHR-OBSERVATION.blood_pressure.v1]");
        AqlClassExpression composition = query.From.Contains.ShouldBeOfType<AqlClassExpression>();
        composition.ArchetypeId.ShouldBeOfType<AqlNodeId>().IsArchetypeId.ShouldBeTrue();
        composition.EhrId.ShouldBeNull();
        AqlClassExpression observation = composition.Contains.ShouldBeOfType<AqlClassExpression>();
        observation.ArchetypeId.ShouldBeOfType<AqlNodeId>().Value.ShouldBe("openEHR-EHR-OBSERVATION.blood_pressure.v1");
        observation.Contains.ShouldBeNull();
    }

    [Fact]
    public void GivenEhrIdParameter_WhenParsed_ThenEhrIdIsExplicitPredicateWithPathAndParameter()
    {
        AqlQuery query = Aql.Parse(BloodPressureQuery);

        AqlEhrIdPredicate ehrId = query.From.EhrId.ShouldNotBeNull();
        ehrId.Path.ToString().ShouldBe("ehr_id/value");
        ehrId.Value.ShouldBeOfType<AqlParameter>().Name.ShouldBe("ehrId");
        ehrId.IsImplicit.ShouldBeFalse();
        ehrId.Position.ShouldBe(new AqlPosition(3, 11));
        query.From.ArchetypeId.ShouldBeNull();
    }

    [Fact]
    public void GivenEhrIdStringLiteral_WhenParsed_ThenEhrIdValueIsString()
    {
        AqlQuery query = Aql.Parse("SELECT e FROM EHR e[ehr_id/value = '5c1d2b0e-31a4-4c27-9f33-6c1f6c7e8a10']");

        query.From.EhrId.ShouldNotBeNull().Value.ShouldBeOfType<AqlStringLiteral>()
            .Value.ShouldBe("5c1d2b0e-31a4-4c27-9f33-6c1f6c7e8a10");
    }

    [Fact]
    public void GivenContainsFollowedByAnd_WhenParsed_ThenContainsTakesTheWholeAndExpression()
    {
        AqlQuery query = Aql.Parse(
            "SELECT c, r FROM EHR e CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1] " +
            "AND COMPOSITION r[openEHR-EHR-COMPOSITION.report.v1]");

        AqlContainmentAnd both = query.From.Contains.ShouldBeOfType<AqlContainmentAnd>();
        both.Operands.Select(o => ((AqlClassExpression)o).Variable).ShouldBe(["c", "r"]);
    }

    [Fact]
    public void GivenParenthesisedContainment_WhenParsed_ThenParenthesesScopeTheContainsOperand()
    {
        AqlQuery query = Aql.Parse(
            "SELECT o, a FROM EHR e CONTAINS (COMPOSITION c CONTAINS OBSERVATION o) AND COMPOSITION d CONTAINS ADMIN_ENTRY a");

        AqlContainmentAnd both = query.From.Contains.ShouldBeOfType<AqlContainmentAnd>();
        both.Operands.Length.ShouldBe(2);
        both.Operands[0].ShouldBeOfType<AqlClassExpression>().Contains.ShouldBeOfType<AqlClassExpression>().Variable.ShouldBe("o");
        both.Operands[1].ShouldBeOfType<AqlClassExpression>().Contains.ShouldBeOfType<AqlClassExpression>().RmType.ShouldBe("ADMIN_ENTRY");
    }

    [Fact]
    public void GivenContainmentOrAndAnd_WhenParsed_ThenAndBindsTighterThanOr()
    {
        AqlQuery query = Aql.Parse(
            "SELECT c FROM COMPOSITION c CONTAINS OBSERVATION o1 OR OBSERVATION o2 AND EVALUATION v");

        AqlContainmentOr either = query.From.Contains.ShouldBeOfType<AqlContainmentOr>();
        either.Operands.Length.ShouldBe(2);
        either.Operands[0].ShouldBeOfType<AqlClassExpression>().Variable.ShouldBe("o1");
        either.Operands[1].ShouldBeOfType<AqlContainmentAnd>().Operands
            .Select(o => o.ShouldBeOfType<AqlClassExpression>().Variable).ShouldBe(["o2", "v"]);
    }

    [Fact]
    public void GivenAndChainInContainment_WhenParsed_ThenOperandsAreFlattened()
    {
        AqlQuery query = Aql.Parse(
            "SELECT c FROM COMPOSITION c CONTAINS OBSERVATION o1 AND OBSERVATION o2 AND OBSERVATION o3");

        query.From.Contains.ShouldBeOfType<AqlContainmentAnd>().Operands.Length.ShouldBe(3);
    }

    [Fact]
    public void GivenClassWithoutVariable_WhenParsed_ThenClassHasNoVariable()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM EHR CONTAINS COMPOSITION c");

        query.From.Variable.ShouldBeNull();
        query.From.RmType.ShouldBe("EHR");
    }

    [Theory]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id='openEHR-EHR-COMPOSITION.triage.v1']", "SELECT c FROM COMPOSITION c[openEHR-EHR-COMPOSITION.triage.v1]", 47)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id = \"openEHR-EHR-COMPOSITION.triage.v1\"]", "SELECT c FROM COMPOSITION c[openEHR-EHR-COMPOSITION.triage.v1]", 49)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id=$archetypeId]", "SELECT c FROM COMPOSITION c[$archetypeId]", 47)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id=openEHR-EHR-COMPOSITION.triage.v1]", "SELECT c FROM COMPOSITION c[openEHR-EHR-COMPOSITION.triage.v1]", 47)]
    public void GivenStandardArchetypePredicateInFrom_WhenParsed_ThenItEqualsTheShorthandPositionedAtTheValue(string standard, string shorthand, int valueColumn)
    {
        AqlQuery expected = Aql.Parse(shorthand);

        AqlQuery actual = Aql.Parse(standard);

        actual.From.ToString().ShouldBe(expected.From.ToString());
        AqlOperand archetypeId = actual.From.ArchetypeId.ShouldNotBeNull();
        archetypeId.ShouldBeOfType(expected.From.ArchetypeId.ShouldNotBeNull().GetType());
        archetypeId.Position.ShouldBe(new AqlPosition(1, valueColumn));
    }

    [Theory]
    [InlineData("o/items[archetype_node_id=at0042]", "o/items[at0042]", 34)]
    [InlineData("o/items[archetype_node_id = at0042 and name/value='Rate']/value", "o/items[at0042 and name/value='Rate']/value", 36)]
    [InlineData("o/items[archetype_node_id=id3.1]", "o/items[id3.1]", 34)]
    [InlineData("o/items[archetype_node_id=openEHR-EHR-CLUSTER.device.v1]", "o/items[openEHR-EHR-CLUSTER.device.v1]", 34)]
    [InlineData("o/items[name/value='Rate' and archetype_node_id=at0042]", "o/items[at0042 and name/value='Rate']", 56)]
    [InlineData("o/items[name/value='Rate' and archetype_node_id = at0042 and value/magnitude>1]", "o/items[at0042 and name/value='Rate' and value/magnitude>1]", 58)]
    [InlineData("o/items[name/value='Rate' and archetype_node_id=id3.1]", "o/items[id3.1 and name/value='Rate']", 56)]
    public void GivenStandardArchetypeNodeIdPredicateInPath_WhenParsed_ThenItEqualsTheShorthandPositionedAtTheValue(string standard, string shorthand, int valueColumn)
    {
        AqlIdentifiedPath expected = Aql.Column(shorthand);

        AqlIdentifiedPath actual = Aql.Column(standard);

        actual.ToString().ShouldBe(expected.ToString());
        AqlPredicate predicate = actual.Path.ShouldNotBeNull().Segments[0].Predicate.ShouldNotBeNull();
        predicate.ArchetypeNodeId.ShouldBeOfType<AqlNodeId>().Position.ShouldBe(new AqlPosition(1, valueColumn));
    }

    [Theory]
    [InlineData(
        "o/items[archetype_node_id='at0042' and archetype_node_id=at0001]/value = 1",
        "o/items[archetype_node_id='at0042' and archetype_node_id=at0001]/value = 1")]
    [InlineData(
        "o/items[archetype_node_id=\"x\" and archetype_node_id=openEHR-EHR-CLUSTER.device.v1]/value = 1",
        "o/items[archetype_node_id='x' and archetype_node_id=openEHR-EHR-CLUSTER.device.v1]/value = 1")]
    [InlineData(
        "o/items[archetype_node_id=$p and archetype_node_id=id3.1]/value = 1",
        "o/items[archetype_node_id=$p and archetype_node_id=id3.1]/value = 1")]
    [InlineData(
        "o/items[name/value='n' and archetype_node_id='x' and archetype_node_id=at0001 and v/m>1]/value = 1",
        "o/items[name/value='n' and archetype_node_id='x' and v/m>1 and archetype_node_id=at0001]/value = 1")]
    public void GivenQuotedOrParameterNodeIdBeforeUnquotedOne_WhenParsedAndRendered_ThenTheReverseOrderIsKeptAndReparses(string where, string expected)
    {
        AqlCondition condition = Aql.Where(where);

        condition.ToString().ShouldBe(expected);
        Aql.Where(expected).ToString().ShouldBe(expected);
        AqlPredicate predicate = condition.ShouldBeOfType<AqlComparison>().Left.Path.ShouldNotBeNull().Segments[0].Predicate.ShouldNotBeNull();
        predicate.ArchetypeNodeId.ShouldBeOfType<AqlNodeId>();
        predicate.Comparisons.ShouldContain(comparison => comparison.Path.ToString() == "archetype_node_id");
    }

    [Theory]
    [InlineData("o/items[at0001 and archetype_node_id=true]/value = 1", "o/items[at0001 and archetype_node_id=true]/value = 1")]
    [InlineData("o/items[at0001 and archetype_node_id=5]/value = 1", "o/items[at0001 and archetype_node_id=5]/value = 1")]
    [InlineData("o/items[at0001 and archetype_node_id=1.5]/value = 1", "o/items[at0001 and archetype_node_id=1.5]/value = 1")]
    [InlineData("o/items[archetype_node_id=false and archetype_node_id=at0001]/value = 1", "o/items[at0001 and archetype_node_id=false]/value = 1")]
    [InlineData("o/items[archetype_node_id=7 and archetype_node_id=at0001 and v/m>1]/value = 1", "o/items[at0001 and archetype_node_id=7 and v/m>1]/value = 1")]
    [InlineData("o/items[at0001 and archetype_node_id!='x']/value = 1", "o/items[at0001 and archetype_node_id!='x']/value = 1")]
    [InlineData("o/items[at0001 and other/archetype_node_id='x']/value = 1", "o/items[at0001 and other/archetype_node_id='x']/value = 1")]
    public void GivenNonStringNonParameterArchetypeNodeIdComparisonBesideNodeId_WhenParsedAndRendered_ThenItIsAnOrdinaryComparison(string where, string expected)
    {
        AqlCondition condition = Aql.Where(where);

        condition.ToString().ShouldBe(expected);
        Aql.Where(expected).ToString().ShouldBe(expected);
    }

    [Fact]
    public void GivenArchetypeParameter_WhenParsed_ThenClassArchetypeIsParameter()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM COMPOSITION c[$archetypeId]");

        query.From.ArchetypeId.ShouldBeOfType<AqlParameter>().Name.ShouldBe("archetypeId");
    }

    [Fact]
    public void GivenNodePredicateWithName_WhenParsed_ThenPredicateHoldsNodeIdAndName()
    {
        AqlIdentifiedPath column = Aql.Column("o/data[at0001]/events[at0006, 'any event']/time");

        AqlPredicate predicate = column.Path!.Segments[1].Predicate.ShouldNotBeNull();
        predicate.ArchetypeNodeId.ShouldBeOfType<AqlNodeId>().Value.ShouldBe("at0006");
        predicate.NameValue.ShouldBeOfType<AqlStringLiteral>().Value.ShouldBe("any event");
        predicate.Comparisons.ShouldBeEmpty();
        column.ToString().ShouldBe("o/data[at0001]/events[at0006, 'any event']/time");
    }

    [Fact]
    public void GivenNodePredicateWithParameterName_WhenParsed_ThenNameIsParameter()
    {
        AqlIdentifiedPath column = Aql.Column("o/data[at0001]/events[at0006, $eventName]");

        column.Path!.Segments[1].Predicate!.NameValue.ShouldBeOfType<AqlParameter>().Name.ShouldBe("eventName");
    }

    [Fact]
    public void GivenNodePredicateAndStandardComparison_WhenParsed_ThenComparisonIsKept()
    {
        AqlIdentifiedPath column = Aql.Column("o/data[at0001]/items[at0004 and name/value='Systolic']/value");

        AqlPredicate predicate = column.Path!.Segments[1].Predicate.ShouldNotBeNull();
        predicate.ArchetypeNodeId!.ToString().ShouldBe("at0004");
        AqlPredicateComparison comparison = predicate.Comparisons.ShouldHaveSingleItem();
        comparison.Path.ToString().ShouldBe("name/value");
        comparison.Operator.ShouldBe(AqlComparisonOperator.Equal);
        comparison.Value.ShouldBeOfType<AqlStringLiteral>().Value.ShouldBe("Systolic");
        column.ToString().ShouldBe("o/data[at0001]/items[at0004 and name/value='Systolic']/value");
    }

    [Theory]
    [InlineData("o/items[items[at0042]/value=1]")]
    [InlineData("o/items[at0001 and items[at0042]/value=1]")]
    public void GivenPredicateComparisonWhoseFirstSegmentIsFiltered_WhenParsed_ThenItIsAcceptedLikeLaterFilteredSegments(string text)
    {
        AqlIdentifiedPath column = Aql.Column(text);

        AqlPredicateComparison comparison = column.Path!.Segments[0].Predicate!.Comparisons.ShouldHaveSingleItem();
        AqlPathSegment first = comparison.Path.Segments[0];
        first.Attribute.ShouldBe("items");
        first.Predicate!.ArchetypeNodeId!.ToString().ShouldBe("at0042");
        comparison.Path.Segments[1].Attribute.ShouldBe("value");
        comparison.Value.ShouldBeOfType<AqlIntegerLiteral>().Value.ShouldBe(1);
        column.ToString().ShouldBe(text);
        Aql.Column(column.ToString()).ToString().ShouldBe(text);
    }

    [Fact]
    public void GivenStandardPredicateOnly_WhenParsed_ThenPredicateHasNoNodeId()
    {
        AqlIdentifiedPath column = Aql.Column("o[name/value=$name]/data");

        AqlPredicate predicate = column.Predicate.ShouldNotBeNull();
        predicate.ArchetypeNodeId.ShouldBeNull();
        predicate.Comparisons.ShouldHaveSingleItem().Value.ShouldBeOfType<AqlParameter>();
        column.ToString().ShouldBe("o[name/value=$name]/data");
    }

    [Fact]
    public void GivenArchetypeIdInPathPredicate_WhenParsed_ThenNodeIdIsArchetypeId()
    {
        AqlIdentifiedPath column = Aql.Column("c/content[openEHR-EHR-SECTION.vital_signs.v1]/items");

        column.Path!.Segments[0].Predicate!.ArchetypeNodeId.ShouldBeOfType<AqlNodeId>().IsArchetypeId.ShouldBeTrue();
    }

    [Fact]
    public void GivenIdCodeWithSpecialisation_WhenParsed_ThenNodeIdIsKept()
    {
        Aql.Column("o/data[id2]/events[id3.1]").ToString().ShouldBe("o/data[id2]/events[id3.1]");
    }

    [Fact]
    public void GivenMultilineQuery_WhenParsed_ThenNodesCarryLineAndColumn()
    {
        AqlQuery query = Aql.Parse("SELECT\r\n  c/name/value\nFROM\n    COMPOSITION c");

        query.Position.ShouldBe(new AqlPosition(1, 1));
        query.Select.Columns[0].Position.ShouldBe(new AqlPosition(2, 3));
        query.From.Position.ShouldBe(new AqlPosition(4, 5));
    }

    [Fact]
    public void GivenLineComments_WhenParsed_ThenCommentsAreIgnored()
    {
        AqlQuery query = Aql.Parse("-- latest compositions\nSELECT c -- the composition\nFROM COMPOSITION c --end");

        query.From.Variable.ShouldBe("c");
    }
}
