// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// The FHIRPath dialect of mapping reads: navigation, schema casts (HAPI aliases such as <c>as(DateTimeType)</c>
/// included), simple <c>where</c>, <c>first()</c> and local <c>resolve()</c>, with <c>$resource</c> and <c>$fhirRoot</c>
/// bound as actual focuses. Anything else is refused at compile time with a positioned issue.
/// </summary>
public class SourceQueryTests
{
    private const string Observation = """
        {"resourceType":"Observation","id":"o","status":"final","effectiveDateTime":"2024-08-22T08:30:00Z",
         "code":{"coding":[{"system":"http://loinc.org","code":"85354-9"}],"text":"bp"},
         "valueQuantity":{"value":120,"unit":"mm[Hg]"},
         "component":[
           {"code":{"coding":[{"code":"8480-6"}]},"valueQuantity":{"value":120}},
           {"code":{"coding":[{"code":"8462-4"}]},"valueQuantity":{"value":80}}]}
        """;

    [Fact]
    public void GivenTwoUnknownStepsInAPredicate_WhenEvaluatedOnSeveralEntries_ThenTheReadKeepsItsMatchesAndReportsEachStepOnce()
    {
        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation"}},{"resource":{"resourceType":"Patient"}}]}""");
        var root = source.Root;
        var query = source.Compile("entry.where((resource).notte.exists() or (resource).notte.empty())", SourceFixture.Origin).ShouldNotBeNull();

        var matches = source.Evaluate(query, root, new SourceScope(root, root), ReferenceTrail.Empty, SourceFixture.Origin, out var complete);

        matches.ShouldNotBeNull().Select(match => match.Element.Element.Location).ShouldBe(["Bundle.entry[0]", "Bundle.entry[1]"]);
        complete.ShouldBeFalse();
        source.Issues.Select(issue => (issue.Code, issue.Line)).ShouldBe([(FhirConnectIssueCodes.FhirSchema, 3), (FhirConnectIssueCodes.FhirSchema, 3)]);
    }

    [Theory]
    [InlineData("unit", false)]
    [InlineData("id", true)]
    public void GivenAStringValuedChoice_WhenReadingAMember_ThenItsOwnTypeDeterminesWhetherAbsenceIsKnown(string member, bool known)
    {
        // unit belongs to another allowed choice type (Quantity), not to the selected string. id is common Element metadata.
        var source = SourceFixture.Read("""{"resourceType":"Observation","valueString":"private"}""");
        var focus = source.Entries[0].Element;
        var query = source.Compile($"value.{member}", SourceFixture.Origin).ShouldNotBeNull();

        source.Evaluate(query, focus, new SourceScope(focus, focus), ReferenceTrail.Empty, SourceFixture.Origin, out var complete).ShouldNotBeNull().ShouldBeEmpty();

        complete.ShouldBe(known);
        source.Codes().ShouldBe(known ? [] : [(FhirConnectIssueCodes.FhirSchema, query.Text)]);
    }

    [Theory]
    [InlineData("value.as(Quantity).value")]
    [InlineData("value.as(QuantityType).value")]
    [InlineData("value.ofType(FHIR.Quantity).value")]
    [InlineData("value.ofType(quantity).value")]
    [InlineData("value.as(FHIR.QuantityType).value")]
    public void GivenACastSpelledWithAHapiAlias_WhenEvaluated_ThenItSelectsTheR4Type(string expression)
    {
        var source = SourceFixture.Read(Observation);

        source.Select(expression, source.Entries[0].Element).Values().ShouldBe(["120"]);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("effective.as(DateTimeType)")]
    [InlineData("effective.as(DateTime)")]
    [InlineData("effective.ofType(dateTime)")]
    public void GivenAPrimitiveCastAlias_WhenEvaluated_ThenItSelectsTheLowerCaseR4Primitive(string expression)
    {
        var source = SourceFixture.Read(Observation);

        var effective = source.Select(expression, source.Entries[0].Element).ShouldHaveSingleItem();

        effective.Element.InstanceType.ShouldBe("dateTime");
        source.ValueOf(effective)!.Value.ToJsonString().ShouldBe("\"2024-08-22T08:30:00Z\"");
    }

    [Fact]
    public void GivenACastToAnotherType_WhenEvaluated_ThenNothingIsSelected()
    {
        var source = SourceFixture.Read(Observation);

        source.Select("effective.as(Period)", source.Entries[0].Element).ShouldBeEmpty();
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheMappingVariables_WhenEvaluated_ThenEachIsBoundToItsOwnFocus()
    {
        var source = SourceFixture.Read(Observation);
        var observation = source.Entries[0].Element;
        var component = source.Select("component", observation)[1];
        var query = source.Compile("$fhirRoot.code.coding.code", SourceFixture.Origin).ShouldNotBeNull();
        var resourceQuery = source.Compile("$resource.status", SourceFixture.Origin).ShouldNotBeNull();
        var scope = new SourceScope(observation, component);

        source.Evaluate(query, observation, scope, ReferenceTrail.Empty, SourceFixture.Origin)!.Values().ShouldBe(["8462-4"]);
        source.Evaluate(resourceQuery, component, scope, ReferenceTrail.Empty, SourceFixture.Origin)!.Values().ShouldBe(["final"]);
        source.Compile("$fhirRoot", SourceFixture.Origin).ShouldNotBeNull();
    }

    [Fact]
    public void GivenAConditionTargetRootWithFirst_WhenEvaluated_ThenOnlyTheFirstOccurrenceIsTheRoot()
    {
        var source = SourceFixture.Read(Observation);

        var root = source.Select("$resource.component.first()", source.Entries[0].Element).ShouldHaveSingleItem();

        source.Select("code.coding.code", root).Values().ShouldBe(["8480-6"]);
        root.Owner.ShouldBeSameAs(source.Entries[0]);
    }

    [Fact]
    public void GivenASimpleWhere_WhenEvaluated_ThenOnlyMatchingOccurrencesAreSelectedInWireOrder()
    {
        var source = SourceFixture.Read(Observation);

        source.Select("component.where(code.coding.code = '8462-4' or code.coding.code = 'x').value.as(Quantity).value", source.Entries[0].Element)
            .Values().ShouldBe(["80"]);
        source.Select("component.where(code.coding.exists() and $this.value.is(Quantity)).code.coding.code", source.Entries[0].Element)
            .Values().ShouldBe(["8480-6", "8462-4"]);
    }

    [Theory]
    [InlineData("descendants()")]
    [InlineData("repeat(component)")]
    [InlineData("code.trace('x')")]
    [InlineData("code | status")]
    [InlineData("code.coding[0]")]
    [InlineData("%resource.status")]
    [InlineData("%fcResource.status")]
    [InlineData("$openEhrRoot.status")]
    [InlineData("$this.status")]
    [InlineData("code.memberOf('http://x')")]
    [InlineData("entry.select((resource).notte)")]
    [InlineData("entry.exists((resource).notte)")]
    [InlineData("value.as(NotAType)")]
    [InlineData("value.as(Observation.component)")]
    [InlineData("code.where(resolve().exists())")]
    [InlineData("code.where(coding.code.matches('.*'))")]
    [InlineData("status + 'x'")]
    [InlineData("code.coding.code.first(1)")]
    [InlineData("status.")]
    [InlineData("")]
    public void GivenAnExpressionOutsideTheReadDialect_WhenCompiled_ThenItIsRefusedWithAPositionedIssue(string expression)
    {
        var source = SourceFixture.Read(Observation);

        source.Compile(expression, SourceFixture.Origin).ShouldBeNull();

        var issue = source.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.MappingName, issue.File, issue.Line, issue.Column, issue.FhirPath)
            .ShouldBe((FhirConnectIssueCodes.FhirPath, FhirConnectIssueSeverity.Warning, "test-mapping", "test.yml", 3, 5, expression));
        issue.OpenEhrPath.ShouldBe(SourceFixture.Origin.OpenEhrPath);
    }

    [Theory]
    [InlineData("hasMember.resolve().first().id")]
    [InlineData("hasMember.resolve().empty()")]
    [InlineData("hasMember.resolve().exists()")]
    [InlineData("hasMember.resolve().code.exists()")]
    [InlineData("hasMember.resolve().is(Observation)")]
    [InlineData("hasMember.resolve().hasMember.resolve().code.first()")]
    public void GivenAFunctionOverTheWholeResolvedCollection_WhenCompiled_ThenItIsRefusedRatherThanAppliedPerTarget(string expression)
    {
        var source = SourceFixture.Read(Observation);

        source.Compile(expression, SourceFixture.Origin).ShouldBeNull();

        var issue = source.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.FhirPath, issue.MappingName, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirPath, expression, "test-mapping", 3));
    }

    [Theory]
    [InlineData("hasMember.first().resolve().id")]
    [InlineData("hasMember.resolve().as(Observation).code.where(coding.exists()).text")]
    [InlineData("hasMember.where(reference.exists()).resolve().id")]
    public void GivenAFunctionBeforeResolveOrInACriterion_WhenCompiled_ThenItIsAccepted(string expression)
    {
        var source = SourceFixture.Read(Observation);

        source.Compile(expression, SourceFixture.Origin).ShouldNotBeNull();
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheSameQuery_WhenCompiledTwice_ThenBothEvaluateAlike()
    {
        var source = SourceFixture.Read(Observation);
        var first = source.Select("component.value.as(QuantityType).value", source.Entries[0].Element).Values();

        source.Select("component.value.as(QuantityType).value", source.Entries[0].Element).Values().ShouldBe(first);
        first.ShouldBe(["120", "80"]);
    }
}
