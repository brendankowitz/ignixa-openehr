// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.ProjectionTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// DECISION p11-value-projection (a): a value converted from FHIR loses, before staging, each optional RM member that the
/// selected template constraint does not declare and the composition builder would refuse, with one positioned,
/// value-free Lossy <c>undeclared-member</c> issue per dropped member. Declared and mandatory members stay; caller
/// context values are never projected.
/// </summary>
public class ToOpenEhrValueProjectionTests
{
    private const string Mappings = """
        - name: "listed"
          with: { fhir: "$resource.value", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]" }
        - name: "declared"
          with: { fhir: "$resource.referenceRange.low", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0005]" }
        - name: "unlisted"
          with: { fhir: "$resource.referenceRange.high", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]" }
        - name: "plain"
          with: { fhir: "$resource.note.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
        - name: "formatted"
          with: { fhir: "$resource.note.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0008]" }
        - name: "coded"
          with: { fhir: "$resource.code", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0009]" }
        - name: "mapped"
          with: { fhir: "$resource.code", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0010]" }
        - name: "single"
          with: { fhir: "$resource.code", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0012]" }
        - name: "setting"
          with: { fhir: "$resource.category", openehr: "$composition/context/setting" }
        """;

    // Every supplied text that could leak is marked SECRET; the units and codes the template checks are not.
    private const string Observation = """
        {"resourceType":"Observation","id":"o1","status":"final","effectiveDateTime":"2024-03-01T10:00:00+01:00",
         "category":[{"coding":[{"system":"openehr","code":"238","display":"SECRET-setting"}]}],
         "code":{"coding":[{"system":"http://loinc.org","code":"8480-6"},{"system":"http://snomed.info/sct","code":"271649006","display":"SECRET-display"}],"text":"SECRET-text"},
         "valueQuantity":{"value":125,"unit":"SECRET-unit","system":"http://unitsofmeasure.org","code":"mm[Hg]"},
         "referenceRange":[{"low":{"value":90,"unit":"mm[Hg]","system":"http://unitsofmeasure.org","code":"mm[Hg]"},
                            "high":{"value":140,"unit":"SECRET-unit","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}],
         "note":[{"text":"SECRET **note**"}]}
        """;

    [Fact]
    public void GivenAFullQuantity_WhenItsConstraintListsOnlyUnits_ThenMagnitudeAndUnitsAreBuiltAndTheUnitSystemAndDisplayAreDroppedAsLossy()
    {
        var result = Run();

        var quantity = Value<DvQuantity>(result, Listed);
        quantity.Magnitude.ShouldBe(125);
        quantity.Units.ShouldBe("mm[Hg]");
        quantity.UnitsSystem.ShouldBeNull();
        quantity.UnitsDisplayName.ShouldBeNull();
        Drops(result, "listed").ShouldBe([Listed + "/value/units_system", Listed + "/value/units_display_name"], ignoreOrder: true);
        Issues(result, "listed").ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.TemplateConstraint, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenProjectedValues_WhenReported_ThenEachDropIsAPositionedLossyWarningAndTheResultIsAtWorstLossy()
    {
        var result = Run();

        var drops = result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember).ToList();
        drops.ShouldNotBeEmpty();
        drops.ShouldAllBe(issue => issue.Severity == FhirConnectIssueSeverity.Warning && issue.File == "maps/start.yml" && issue.Line > 0
            && issue.MappingName != null && issue.OpenEhrPath!.StartsWith(Items, StringComparison.Ordinal));
        drops.Select(issue => issue.OpenEhrPath).ShouldBeUnique();
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.TemplateConstraint || issue.Severity == FhirConnectIssueSeverity.Fatal, InboundHarness.Describe(result));
        result.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenAQuantityConstraintThatListsNoUnits_WhenProjected_ThenTheMandatoryMagnitudeAndUnitsAreNeverDropped()
    {
        var result = Run();

        var quantity = Value<DvQuantity>(result, Unlisted);
        quantity.Magnitude.ShouldBe(140);
        quantity.Units.ShouldBe("mm[Hg]");
        Drops(result, "unlisted").ShouldBe([Unlisted + "/value/units_system", Unlisted + "/value/units_display_name"], ignoreOrder: true);
    }

    [Fact]
    public void GivenAQuantityConstraintThatDeclaresUnitSystemAndDisplay_WhenConverted_ThenBothAreKeptWithoutAnIssue()
    {
        var result = Run();

        var quantity = Value<DvQuantity>(result, Declared);
        quantity.Magnitude.ShouldBe(90);
        quantity.UnitsSystem.ShouldBe("http://unitsofmeasure.org");
        quantity.UnitsDisplayName.ShouldBe("mm[Hg]");
        Issues(result, "declared").ShouldBeEmpty(InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenMarkdown_WhenItsTextConstraintDoesNotDeclareFormatting_ThenTheTextIsKeptAndTheFormattingIsDroppedAsLossy()
    {
        var result = Run();

        var text = Value<DvText>(result, Plain);
        text.Value.ShouldBe("SECRET **note**");
        text.Formatting.ShouldBeNull();
        Drops(result, "plain").ShouldBe([Plain + "/value/formatting"]);
    }

    [Fact]
    public void GivenMarkdown_WhenItsTextConstraintDeclaresFormatting_ThenTheFormattingIsKeptWithoutAnIssue()
    {
        var result = Run();

        Value<DvText>(result, Formatted).Formatting.ShouldNotBeNull();
        Issues(result, "formatted").ShouldBeEmpty(InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenExtraCodings_WhenTheCodedConstraintDoesNotDeclareMappings_ThenThePrimaryCodeIsKeptAndTheMappingsAreDroppedAsLossy()
    {
        var result = Run();

        var coded = Value<DvCodedText>(result, Coded);
        coded.DefiningCode!.CodeString.ShouldBe("8480-6");
        coded.DefiningCode.TerminologyId!.Value.ShouldBe("http://loinc.org");
        coded.Mappings.ShouldBeNull();
        Drops(result, "coded").ShouldBe([Coded + "/value/mappings"]);
    }

    [Fact]
    public void GivenExtraCodings_WhenTheCodedConstraintDeclaresMappings_ThenTheyAreKeptAndOnlyAnUndeclaredMemberInsideThemIsDropped()
    {
        // The TERM_MAPPING constraint declares no target, so the target CODE_PHRASE keeps its mandatory members and
        // loses its optional preferred term: the projection recurses into the value.
        var result = Run();

        var target = Value<DvCodedText>(result, Mapped).Mappings.ShouldHaveSingleItem().Target!;
        target.CodeString.ShouldBe("271649006");
        target.TerminologyId!.Value.ShouldBe("http://snomed.info/sct");
        target.PreferredTerm.ShouldBeNull();
        Drops(result, "mapped").ShouldBe([Mapped + "/value/mappings[1]/target/preferred_term"]);
    }

    [Fact]
    public void GivenTwoExtraCodingsWithDisplays_WhenTheirTermMappingsAreProjected_ThenEachDropIsReportedAtItsOwnListPosition()
    {
        var json = Observation.Replace(
            "{\"system\":\"http://snomed.info/sct\",\"code\":\"271649006\",\"display\":\"SECRET-display\"}",
            "{\"system\":\"http://snomed.info/sct\",\"code\":\"271649006\",\"display\":\"SECRET-display\"},{\"system\":\"http://snomed.info/sct\",\"code\":\"72313002\",\"display\":\"SECRET-second\"}",
            StringComparison.Ordinal);

        var result = InboundHarness.Run(Repository(), Template, json);

        Value<DvCodedText>(result, Mapped).Mappings!.Select(mapping => mapping.Target!.PreferredTerm).ShouldBe([null, null]);
        Drops(result, "mapped").ShouldBe([Mapped + "/value/mappings[1]/target/preferred_term", Mapped + "/value/mappings[2]/target/preferred_term"]);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenProjectedValues_WhenReported_ThenNoIssueDisclosesASuppliedValue()
    {
        var result = Run();

        InboundHarness.ShouldNotDisclose(result, "SECRET");
        InboundHarness.ShouldNotDisclose(result, "unitsofmeasure");
        InboundHarness.ShouldNotDisclose(result, "271649006");
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember).Select(issue => issue.Message).Distinct().ShouldHaveSingleItem();
    }

    [Fact]
    public void GivenAMappedConstructionContextField_WhenItCarriesAnUndeclaredMember_ThenItIsNotProjectedBecauseNothingRefusesIt()
    {
        // The builder copies construction-context values without the whole-value shape check, and template validation
        // ignores undeclared attributes, so there is nothing to project.
        var result = Run();

        InboundHarness.Value(result).Context!.Setting!.DefiningCode!.PreferredTerm.ShouldBe("SECRET-setting");
        Drops(result, "setting").ShouldBeEmpty();
    }

    [Fact]
    public void GivenACallerContextValueWithAnUndeclaredMember_WhenConverted_ThenItIsNeitherProjectedNorReported()
    {
        var context = InboundHarness.Context(ProjectionTemplate.TemplateId) with
        {
            Language = new Rm.CodePhrase { TerminologyId = new TerminologyId { Value = "ISO_639-1" }, CodeString = "en", PreferredTerm = "English" },
        };

        var result = InboundHarness.Run(Repository(), Template, Observation, context);

        InboundHarness.Value(result).Language!.PreferredTerm.ShouldBe("English");
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember && issue.MappingName == null);
        result.Issues.ShouldNotContain(issue => issue.OpenEhrPath == "/language");
    }

    [Fact]
    public void GivenAValueMissingAMandatoryMember_WhenProjected_ThenNothingIsAddedAndItIsStillRefused()
    {
        // A converter's coded text without its mandatory defining code: the undeclared mappings go, the gap stays.
        var converter = new CodedWithoutDefiningCode();

        var refused = new FhirConnectEngine(Repository(), converter, [Template])
            .ToOpenEhr(InboundHarness.Node(Observation), ProjectionTemplate.TemplateId, InboundHarness.Context(ProjectionTemplate.TemplateId));

        InboundHarness.Select(InboundHarness.Value(refused), Coded + "/value").ShouldBeEmpty();
        Issues(refused, "coded").ShouldContain(issue => issue.Code == FhirConnectIssueCodes.TemplateConstraint && issue.OpenEhrPath == Coded + "/value", InboundHarness.Describe(refused));
    }

    [Fact]
    public void GivenAComparatorTheTemplateDoesNotDeclare_WhenConverted_ThenTheValueIsRefusedAtTheComparatorAndNothingOfItIsReported()
    {
        // "<5" is not "5": dropping the comparator would change what the value asserts (coordinator ruling on C1).
        var json = Observation.Replace("\"valueQuantity\":{\"value\":125,", "\"valueQuantity\":{\"value\":125,\"comparator\":\"<\",", StringComparison.Ordinal);

        var result = InboundHarness.Run(Repository(), Template, json);

        InboundHarness.Select(InboundHarness.Value(result), Listed + "/value").ShouldBeEmpty();
        var refusal = Issues(result, "listed").ShouldHaveSingleItem(InboundHarness.Describe(result));
        (refusal.Code, refusal.Severity, refusal.OpenEhrPath).ShouldBe((FhirConnectIssueCodes.TemplateConstraint, FhirConnectIssueSeverity.Warning, Listed + "/value/magnitude_status"));
        refusal.Message.ShouldBe("the template does not declare this member of the value, and dropping it would change what the value asserts, so the value is not mapped");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void GivenANoteWithItsOwnLanguage_WhenItsTextConstraintDoesNotDeclareLanguage_ThenTheValueIsRefusedAtTheLanguage(string noteLanguage)
    {
        // The entry's language is English (the caller's context). A German "Gift" must not become an English one, and the
        // effective entry language is not known while staging, so even a matching language refuses (fail closed).
        var json = Observation.Replace(
            "\"note\":[{\"text\":\"SECRET **note**\"}]",
            $$$"""
            "note":[{"text":"SECRET-Gift","_text":{"extension":[{"url":"http://hl7.org/fhir/StructureDefinition/language","valueCode":"{{{noteLanguage}}}"}]}}]
            """,
            StringComparison.Ordinal);

        var result = InboundHarness.Run(Repository(), Template, json);

        InboundHarness.Value(result).Language!.CodeString.ShouldBe("en");
        InboundHarness.Select(InboundHarness.Value(result), Plain + "/value").ShouldBeEmpty();
        var refusal = Issues(result, "plain").ShouldHaveSingleItem(InboundHarness.Describe(result));
        (refusal.Code, refusal.OpenEhrPath).ShouldBe((FhirConnectIssueCodes.TemplateConstraint, Plain + "/value/language"));
        refusal.Message.ShouldBe("the template does not declare this member of the value, and dropping it would change what the value asserts, so the value is not mapped");
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAnUndeclaredMandatoryContainer_WhenProjected_ThenItIsNotDroppedAndTheValueIsStillRefused()
    {
        // DV_PARAGRAPH.items is mandatory, and the builder refuses it undeclared; dropping it would only hide the gap.
        var fixture = new PlanFixture(Template);
        var paragraph = new DvParagraph { Items = [new DvText { Value = "line", Formatting = "text/plain" }] };

        fixture.Plan.Stage(PlanFixture.Origin(10), OpenEhrScope.Root, [Projectable(fixture, Paragraph + "/value", paragraph)]).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.TemplateConstraint, 10, Paragraph + "/value")]);
        paragraph.Items[0].Formatting.ShouldBe("text/plain");
    }

    [Fact]
    public void GivenMoreCodingsThanTheDeclaredMappingsAllow_WhenConverted_ThenTheValueIsRefusedAsAdmissionRefusesItAndNoDropIsReported()
    {
        // Three codings make two term mappings where the template allows one; the defining coding's display would be
        // dropped too, but nothing of a refused value is reported as kept.
        var json = Observation.Replace(
            "{\"system\":\"http://loinc.org\",\"code\":\"8480-6\"}",
            "{\"system\":\"http://loinc.org\",\"code\":\"8480-6\",\"display\":\"SECRET-defining\"},{\"system\":\"http://snomed.info/sct\",\"code\":\"72313002\",\"display\":\"SECRET-third\"}",
            StringComparison.Ordinal);

        var result = InboundHarness.Run(Repository(), Template, json);

        InboundHarness.Select(InboundHarness.Value(result), OneMapping + "/value").ShouldBeEmpty();
        var refusal = Issues(result, "single").ShouldHaveSingleItem(InboundHarness.Describe(result));
        (refusal.Code, refusal.OpenEhrPath, refusal.Message).ShouldBe(
            (FhirConnectIssueCodes.TemplateConstraint, OneMapping + "/value", "a populated list of the value has more members than the template allows"));
    }

    [Fact]
    public void GivenAnOverCapacityListOfManyItems_WhenStaged_ThenItIsRefusedOnItsCountAloneWithoutSpendingWorkOnItsItems()
    {
        var fixture = new PlanFixture(Template);
        var target = PlanFixture.Code("SNOMED-CT", "1");
        target.PreferredTerm = "one";
        var coded = new DvCodedText
        {
            Value = "coded",
            DefiningCode = PlanFixture.Code("local", "at1"),
            Mappings = [.. Enumerable.Repeat(new TermMapping { Match = '=', Target = target }, 200_000)],
        };
        var before = fixture.Plan.Work;

        fixture.Plan.Stage(PlanFixture.Origin(10), OpenEhrScope.Root, [Projectable(fixture, OneMapping + "/value", coded)]).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.TemplateConstraint, 10, OneMapping + "/value")]);
        (fixture.Plan.Work - before).ShouldBeLessThan(100);
        fixture.Plan.Stage(PlanFixture.Origin(11), OpenEhrScope.Root, [Projectable(fixture, Listed + "/value", PlanFixture.Quantity(1))]).ShouldBeTrue();
    }

    internal static OpenEhrWrite Projectable(PlanFixture fixture, string path, object value) => new(fixture.Target(path), value) { Projectable = true };

    private static FhirConnectRepository Repository() => InboundHarness.Repository(ProjectionTemplate.TemplateId, ObservationArchetype, "Observation", Mappings);

    private static FhirConnectResult<Composition> Run() => InboundHarness.Run(Repository(), Template, Observation);

    private static T Value<T>(FhirConnectResult<Composition> result, string element) =>
        InboundHarness.Select(InboundHarness.Value(result), element + "/value").ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldBeOfType<T>();

    private static FhirConnectIssue[] Issues(FhirConnectResult<Composition> result, string mapping) =>
        [.. result.Issues.Where(issue => issue.MappingName == mapping && issue.Code != FhirConnectIssueCodes.DataType)];

    private static string?[] Drops(FhirConnectResult<Composition> result, string mapping) =>
        [.. result.Issues.Where(issue => issue.MappingName == mapping && issue.Code == FhirConnectIssueCodes.UndeclaredMember).Select(issue => issue.OpenEhrPath)];

    /// <summary>The real converter, except that a coded text comes back with its term mappings and without its defining code.</summary>
    private sealed class CodedWithoutDefiningCode : IDataTypeConverter
    {
        private readonly DataTypeConverter _inner = new();

        public ConversionResult<FhirValue> ToFhir(object dv, string targetFhirType, ConversionOptions options) => _inner.ToFhir(dv, targetFhirType, options);

        public ConversionResult<object> ToOpenEhr(FhirValue value, string targetRmType, ConversionOptions options)
        {
            var result = _inner.ToOpenEhr(value, targetRmType, options);
            return result.Value is DvCodedText { Mappings: not null } coded
                ? new ConversionResult<object>(new DvCodedText { Value = coded.Value, Mappings = coded.Mappings }, result.Fidelity, result.Issues)
                : result;
        }
    }
}
