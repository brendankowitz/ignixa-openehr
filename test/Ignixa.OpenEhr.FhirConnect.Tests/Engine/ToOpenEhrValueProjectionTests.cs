// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// DECISION p11-value-projection (a): a value converted from FHIR loses, before staging, each optional RM member that the
/// selected template constraint does not declare and the composition builder would refuse, with one positioned,
/// value-free Lossy <c>undeclared-member</c> issue per dropped member. Declared and mandatory members stay; caller
/// context values are never projected.
/// </summary>
public class ToOpenEhrValueProjectionTests
{
    private const string TemplateId = "fhirconnect.projection.en.v1";
    private const string ObservationArchetype = "openEHR-EHR-OBSERVATION.projection_test.v1";
    private const string Items = "/content[" + ObservationArchetype + "]/data[at0001]/events[at0002]/data[at0003]";
    private const string Listed = Items + "/items[at0004]";
    private const string Declared = Items + "/items[at0005]";
    private const string Unlisted = Items + "/items[at0006]";
    private const string Plain = Items + "/items[at0007]";
    private const string Formatted = Items + "/items[at0008]";
    private const string Coded = Items + "/items[at0009]";
    private const string Mapped = Items + "/items[at0010]";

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

    private static readonly Lazy<OperationalTemplate> Parsed = new(Parse);

    private static OperationalTemplate Template => Parsed.Value;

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
        Drops(result, "mapped").ShouldBe([Mapped + "/value/mappings/target/preferred_term"]);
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
        var context = InboundHarness.Context(TemplateId) with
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
            .ToOpenEhr(InboundHarness.Node(Observation), TemplateId, InboundHarness.Context(TemplateId));

        InboundHarness.Select(InboundHarness.Value(refused), Coded + "/value").ShouldBeEmpty();
        Issues(refused, "coded").ShouldContain(issue => issue.Code == FhirConnectIssueCodes.TemplateConstraint && issue.OpenEhrPath == Coded + "/value", InboundHarness.Describe(refused));
    }

    [Fact]
    public void GivenAnUndeclaredMandatoryContainer_WhenProjected_ThenItIsNotDroppedAndTheValueIsStillRefused()
    {
        // DV_PARAGRAPH.items is mandatory, and the builder refuses it undeclared; dropping it would only hide the gap.
        var fixture = new PlanFixture(Template);
        var leaf = fixture.Target(Items + "/items[at0011]/value");
        var paragraph = new DvParagraph { Items = [new DvText { Value = "line", Formatting = "text/plain" }] };

        fixture.Plan.Project(PlanFixture.Origin(10), leaf, paragraph, null).ShouldBeSameAs(paragraph);
        fixture.Plan.Stage(PlanFixture.Origin(10), OpenEhrScope.Root, [new OpenEhrWrite(leaf, paragraph)]).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.TemplateConstraint, 10, Items + "/items[at0011]/value")]);
    }

    private static FhirConnectRepository Repository() => InboundHarness.Repository(TemplateId, ObservationArchetype, "Observation", Mappings);

    private static FhirConnectResult<Composition> Run() => InboundHarness.Run(Repository(), Template, Observation);

    private static T Value<T>(FhirConnectResult<Composition> result, string element) =>
        InboundHarness.Select(InboundHarness.Value(result), element + "/value").ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldBeOfType<T>();

    private static FhirConnectIssue[] Issues(FhirConnectResult<Composition> result, string mapping) =>
        [.. result.Issues.Where(issue => issue.MappingName == mapping && issue.Code != FhirConnectIssueCodes.DataType)];

    private static string?[] Drops(FhirConnectResult<Composition> result, string mapping) =>
        [.. result.Issues.Where(issue => issue.MappingName == mapping && issue.Code == FhirConnectIssueCodes.UndeclaredMember).Select(issue => issue.OpenEhrPath)];

    private static OperationalTemplate Parse()
    {
        var declaredQuantity = "<children xsi:type=\"C_DV_QUANTITY\"><rm_type_name>DV_QUANTITY</rm_type_name>" + Occurrences(1, 1) + "<node_id></node_id>"
            + "<list><units>mm[Hg]</units><units_system>http://unitsofmeasure.org</units_system><units_display_name>mm[Hg]</units_display_name></list></children>";
        var formatted = Complex("DV_TEXT", string.Empty, Occurrences(1, 1), Single("formatting"));
        var mapped = Complex("DV_CODED_TEXT", string.Empty, Occurrences(1, 1), Multiple("mappings", 0, null, Complex("TERM_MAPPING", string.Empty, Occurrences(0, null))));

        var observation = Root("OBSERVATION", ObservationArchetype, Occurrences(0, null),
            [
                Single("data",
                    Complex("HISTORY", "at0001", Occurrences(1, 1),
                        Multiple("events", 0, null,
                            Complex("EVENT", "at0002", Occurrences(0, null),
                                Single("data",
                                    Complex("ITEM_TREE", "at0003", Occurrences(1, 1),
                                        Multiple("items", 0, null,
                                            Complex("ELEMENT", "at0004", Occurrences(0, 1), Single("value", Quantity("mm[Hg]"))),
                                            Complex("ELEMENT", "at0005", Occurrences(0, 1), Single("value", declaredQuantity)),
                                            Complex("ELEMENT", "at0006", Occurrences(0, 1), Single("value", Quantity(null))),
                                            Complex("ELEMENT", "at0007", Occurrences(0, 1), Single("value", Leaf("DV_TEXT"))),
                                            Complex("ELEMENT", "at0008", Occurrences(0, 1), Single("value", formatted)),
                                            Complex("ELEMENT", "at0009", Occurrences(0, 1), Single("value", Leaf("DV_CODED_TEXT"))),
                                            Complex("ELEMENT", "at0010", Occurrences(0, 1), Single("value", mapped)),
                                            Complex("ELEMENT", "at0011", Occurrences(0, 1), Single("value", Leaf("DV_PARAGRAPH")))))))))),
            ],
            Terms(("at0000", "Projection test"), ("at0001", "History"), ("at0002", "Any event"), ("at0003", "Tree"), ("at0004", "Listed"),
                ("at0005", "Declared"), ("at0006", "Unlisted"), ("at0007", "Plain"), ("at0008", "Formatted"), ("at0009", "Coded"), ("at0010", "Mapped"),
                ("at0011", "Paragraph")));

        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{TemplateId}</value></template_id>
              <concept>Projection report</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {Multiple("content", 0, null, observation)}
                <archetype_id><value>openEHR-EHR-COMPOSITION.projection_report.v1</value></archetype_id>
                {Terms(("at0000", "Projection report"))}
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var template = OperationalTemplateParser.Parse(stream);
        template.Issues.ShouldBeEmpty();
        return template;
    }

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
