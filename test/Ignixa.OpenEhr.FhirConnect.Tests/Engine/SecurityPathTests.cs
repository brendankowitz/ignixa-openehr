// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

public class SecurityPathTests
{
    private const string Status = "- name: status\n  with: { fhir: '$resource.status', value: final }\n";
    private const string Label = "- name: label\n  with: { fhir: '$resource.meta.security.code', value: TEST }";

    [Fact]
    public void GivenAManualExtensionUrlNeverCompleted_WhenBuilding_ThenTheExtensionIsUnmapped()
    {
        var result = Map("""
            - name: partial
              with: { fhir: '$resource' }
              manual:
                - name: fields
                  fhir:
                    - { path: extension.url, value: 'urn:sample' }
            """);

        var resource = SingleResource(result);
        Text(resource, "status").ShouldBe("final");
        resource.ContainsKey("extension").ShouldBeFalse();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe(("incomplete-extension", "partial", "Observation.extension"));
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
        issue.Message.ShouldNotContain("urn:sample");
    }

    [Theory]
    [InlineData("subject", "Patient", false)]
    [InlineData("subject", "Patient", true)]
    [InlineData("specimen", "Specimen", false)]
    [InlineData("specimen", "Specimen", true)]
    public void GivenACopyAndACommittedContainedLabel_WhenItsSingletonLinkIsReplaced_ThenTheOwnerIsNotReleased(string field, string type, bool replace)
    {
        var mappings = $$"""
            - name: first
              with: { fhir: '$resource.{{field}}' }
              reference:
                resourceType: {{type}}
                mappings:
                  - name: copy
                    with: { fhir: '$resource.code.text', value: 'sample copy' }
                  - name: label
                    with: { fhir: '$fhirRoot.meta.security.code', value: R }
            """;
        if (replace)
        {
            mappings += "\n" + $$"""
                - name: second
                  with: { fhir: '$resource.{{field}}' }
                  reference:
                    resourceType: {{type}}
                    mappings:
                      - name: id
                        with: { fhir: '$fhirRoot.id', value: x2 }
                """;
        }

        var result = Map(mappings);
        if (replace)
        {
            AssertWithheld(result);
            result.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).MappingName.ShouldBe("label");
        }
        else
        {
            var owner = SingleResource(result);
            Text(owner, "code", "text").ShouldBe("sample copy");
            owner["meta"]!["security"]!.ToJsonString().ShouldBe("""[{"code":"R"}]""");
        }
    }

    [Theory]
    [InlineData("R", true)]
    [InlineData("bad  code", false)]
    public void GivenAValueCopiedFromAReferenceFrameToItsOwner_WhenTheContainedLabelFails_ThenTheObservationIsWithheld(string code, bool valid)
    {
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
            - name: performer
              with: { fhir: '$resource.performer', openehr: '$archetype/data/events/data/items[at0004]' }
              reference:
                resourceType: Practitioner
                mappings:
                  - name: name
                    with: { fhir: '$fhirRoot.name.text' }
                  - name: copy
                    with: { fhir: '$resource.code.text' }
                  - name: label
                    with: { fhir: '$fhirRoot.meta.security.code', value: '{{code}}' }
            """), Context("OBSERVATION.a", ["OBSERVATION.a"]));
        var composition = TestComposition(Observation(Event("2024-01-01T10:00:00Z", Element("at0004", DvText("sample practitioner")))));
        var result = Run(repository, composition);
        if (valid)
        {
            var owner = SingleResource(result);
            Text(owner, "code", "text").ShouldBe("sample practitioner");
            Text(Items(owner, "contained").ShouldHaveSingleItem(), "name", "text").ShouldBe("sample practitioner");
            Text(owner, "meta", "security", "code").ShouldBe("R");
        }
        else
        {
            AssertWithheld(result);
            var issue = result.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
            (issue.MappingName, issue.FhirPath).ShouldBe(("label", "Practitioner.meta.security.code"));
            issue.Message.ShouldNotContain("sample practitioner");
            issue.Message.ShouldNotContain(code);
        }
    }

    [Theory]
    [InlineData("Period", false)]
    [InlineData("DateTimeType", true)]
    [InlineData("Quantity", true)]
    public void GivenALabelBehindAFhirConditionTypeGuard_WhenTheTypeCheckDecides_ThenAProvenSkipIsReportedWithoutWithholding(string criterion, bool applies)
    {
        var targetRoot = criterion == "Quantity" ? "$resource.value" : "$resource.effective";
        var result = Map($$"""
            - name: date
              with: { fhir: "$resource.effective.as(DateTimeType)", value: "2024-02" }
            - name: label
              with: { fhir: "$resource.meta.security.code", value: TEST }
              fhirCondition:
                targetRoot: "{{targetRoot}}"
                operator: type
                criteria: "{{criterion}}"
            """);

        // F63(3): a populated dateTime proves a Period guard excludes the label, which then needs no write: the skip is
        // reported, as without a label guard, and withholds nothing. A guard that holds, or reaches nothing (value),
        // runs the label.
        var resource = SingleResource(result);
        Text(resource, "effectiveDateTime").ShouldBe("2024-02");
        if (applies)
        {
            Text(resource, "meta", "security", "code").ShouldBe("TEST");
            result.Issues.ShouldBeEmpty();
            return;
        }

        resource.ContainsKey("meta").ShouldBeFalse();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.MappingSkipped, "label", "Observation.effective"));
        issue.OpenEhrPath.ShouldNotBeNullOrEmpty();
        issue.Line.ShouldBeGreaterThan(0);
        issue.Message.ShouldNotContain("TEST");
        issue.Message.ShouldNotContain("2024-02");
        result.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenATypeGuardTargetTheForwardGrammarCannotRead_WhenMapping_ThenItIsNotAProvenSkipAndFailsClosed(bool label)
    {
        var target = label ? "$resource.meta.security.code" : "$resource.code.text";
        var result = Map($$"""
            - name: date
              with: { fhir: "$resource.effective.as(DateTimeType)", value: "2024-02" }
            - name: guarded
              with: { fhir: "{{target}}", value: TEST }
              fhirCondition:
                targetRoot: "$resource.effective.first()"
                operator: type
                criteria: "Period"
            """);

        // A targetRoot the writer cannot read decides nothing: unlike a valid path that reaches nothing, the guard is
        // undecidable. It is reported through the guarded path (a pending label withholds its owner), and the mapping
        // is not applied.
        if (label)
        {
            AssertWithheld(result);
            result.Issues.Select(i => i.Code).ShouldBe([FhirConnectIssueCodes.UnsupportedConstruct, FhirConnectIssueCodes.ResourceWithheld]);
            return;
        }

        var resource = SingleResource(result);
        Text(resource, "effectiveDateTime").ShouldBe("2024-02");
        resource.ContainsKey("code").ShouldBeFalse();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.UnsupportedConstruct, "guarded", "$resource.effective.first()"));
        issue.OpenEhrPath.ShouldNotBeNullOrEmpty();
        issue.Message.ShouldNotContain("TEST");
    }

    [Fact]
    public void GivenARefusedProfile_WhenThereIsNoSecurityPath_ThenAnOtherwisePopulatedObservationIsStillEmitted()
    {
        var result = Map("""
            - name: profile
              with: { fhir: '$resource.meta.profile', value: '' }
            """);

        Text(SingleResource(result), "status").ShouldBe("final");
        result.Issues.ShouldHaveSingleItem().Code.ShouldNotBe(FhirConnectIssueCodes.ResourceWithheld);
    }

    [Theory]
    [InlineData("$resource")]
    [InlineData("$resource.entry.resource")]
    public void GivenASecurityPredicateBeforeAnExtensionValue_WhenLoading_ThenTheTargetIsRejected(string anchor)
    {
        DocumentReading.ReadModel(Indent($$"""
            - name: metadata
              with: { fhir: "{{anchor}}.meta.where(security.code='TEST').extension.value.ofType(Meta).versionId", value: example }
            """)).SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirPath);
    }

    [Fact]
    public void GivenAnUnknownAnchorWithoutALabelPath_WhenLoading_ThenTheNestedTargetIsRejected()
    {
        var issue = DocumentReading.ReadModel(Indent("""
            - name: reference
              with: { fhir: '$resource.performer' }
              reference:
                resourceType: Practitioner
                mappings:
                  - name: label
                    with: { fhir: '$unknown', value: TEST }
            """)).SingleIssue();
        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.FhirPath, "/mappings/0/reference/mappings/0/with/fhir"));
    }

    [Theory]
    [InlineData("$resource.extension")]
    [InlineData("$resource.meta.extension")]
    public void GivenAClearlyTypedExtensionValue_WhenClassifying_ThenItIsNotResourceMetadata(string extension)
    {
        var mapping = $$"""
            - name: extension
              with: { fhir: '{{extension}}.value.ofType(FHIR.Meta).security.code', value: '' }
            """;

        if (extension == "$resource.meta.extension")
        {
            DocumentReading.ReadModel(Indent(mapping)).SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirPath);
        }
        else
        {
            var result = Map(mapping);
            Text(SingleResource(result), "status").ShouldBe("final");
            result.Issues.ShouldHaveSingleItem().Code.ShouldNotBe(FhirConnectIssueCodes.ResourceWithheld);
        }
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("followedBy")]
    public void GivenAComposedLabelBelowAMetaExtensionValue_WhenLoading_ThenTheTargetIsRejectedAndReported(string binding)
    {
        // F46: a Meta inside the resource Meta's extension is not the resource's label, and the canonical metadata rule
        // does not reclassify it. Rejecting it is conservative, and it is a positioned load error, never a silent skip.
        var mapping = binding == "manual" ? """
            - name: bind
              with: { fhir: '$resource.meta' }
              manual:
                - name: label
                  fhir:
                    - { path: 'extension.value.ofType(Meta).security.code', value: TEST }
            """ : """
            - name: bind
              type: NONE
              with: { fhir: '$resource.meta' }
              followedBy:
                mappings:
                  - name: label
                    with: { fhir: '$fhirRoot.extension.value.ofType(Meta).security.code', value: TEST }
            """;

        var issue = DocumentReading.ReadModel(Indent(mapping)).SingleIssue();

        (issue.Severity, issue.Code).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath));
        issue.Pointer.ShouldBe(binding == "manual" ? "/mappings/0/manual/0/fhir/0/path" : "/mappings/0/followedBy/mappings/0/with/fhir");
        issue.Line.ShouldBeGreaterThan(0);
        issue.Message.ShouldNotContain("TEST");
    }

    [Theory]
    [InlineData("operator: 'one of', criteria: 'not selected'")]
    [InlineData("operator: 'not empty'")]
    public void GivenARefusedManualItem_WhenALaterItemCarriesALabel_ThenTheOwnerIsWithheldAndTheWithholdingIsReported(string condition)
    {
        var result = Map($$"""
            - name: fields
              with: { fhir: '$resource' }
              manual:
                - name: refused
                  fhir:
                    - { path: unknown, value: example }
                - name: label
                  openehrCondition: { targetRoot: '$archetype', targetAttribute: 'name/value', {{condition}} }
                  fhir:
                    - { path: meta.security.code, value: TEST }
            """);

        // F46, conservative by design: the guard of a manual item also covers the labels of later items, bound before
        // their conditions are evaluated, so a label that turns out not to apply (the first case) still withholds the
        // owner. The over-withholding is reported at the refused write, never silent.
        AssertWithheld(result);
        result.Issues.Select(i => i.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
        var withheld = result.Issues[1];
        (withheld.MappingName, withheld.FhirPath).ShouldBe(("fields", result.Issues[0].FhirPath));
    }

    [Theory]
    [InlineData("reference")]
    [InlineData("slot")]
    [InlineData("manual source")]
    public void GivenAnUnresolvedLabelPath_WhenMapping_ThenTheResourceIsWithheld(string refusal)
    {
        var mapping = refusal switch
        {
            "reference" => "- name: route\n  with: { fhir: '$resource.status' }\n  reference:\n    resourceType: Observation\n    mappings:\n" + Indent(Label),
            "slot" => "- name: route\n  with: { fhir: '$resource' }\n  slotArchetype: CLUSTER.label",
            "manual source" => """
                - name: route
                  with: { openehr: '$archetype/unknown' }
                  manual:
                    - name: constant
                      fhir:
                        - { path: '$resource.meta.security.code', value: TEST }
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
        };
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + mapping),
            MapModel("CLUSTER.label", ClusterArchetype, "Observation", Label), Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.label"]));

        var result = Run(repository, TestComposition(Observation()));

        AssertWithheld(result);
    }

    [Fact]
    public void GivenAStructuralMetaBinding_WhenTheManualConditionIsFalse_ThenNoLabelIsRequired()
    {
        var result = Map("""
            - name: bind
              with: { fhir: '$resource.meta' }
              manual:
                - name: conditional
                  openehrCondition: { targetRoot: '$archetype', targetAttribute: 'name/value', operator: 'one of', criteria: 'not selected' }
                  fhir:
                    - { path: security.code, value: TEST }
            """);

        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnAbsentOptionalSource_WhenAProtectedConstantIsSkipped_ThenTheSkipIsReportedWithoutWithholding(bool siblingLabel)
    {
        const string Source = "$archetype/data/events/data/items[at0004]";
        var result = Map(siblingLabel ? $$"""
            - name: frame
              type: NONE
              with: { fhir: '$resource' }
              followedBy:
                mappings:
                  - name: marker
                    with: { fhir: '$fhirRoot.code.text', openehr: '{{Source}}', value: 'sample marker' }
            """ + "\n" + Indent(Label) : $$"""
            - name: marker
              with: { fhir: '$resource.meta.security', openehr: '{{Source}}', value: TEST }
            """);

        // F63(2): a protected constant is written only at matching data; absent data requires no label, so the owner
        // survives, but the skip is reported (an unprotected leaf would have written at the preceding occurrence).
        var resource = SingleResource(result);
        Text(resource, "status").ShouldBe("final");
        resource.ContainsKey("code").ShouldBeFalse();
        resource.ContainsKey("meta").ShouldBe(siblingLabel);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.MappingName).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, "marker"));
        issue.FhirPath.ShouldBe(siblingLabel ? "$fhirRoot.code.text" : "$resource.meta.security");
        issue.OpenEhrPath.ShouldNotBeNullOrEmpty();
        (issue.Line, issue.Column).ShouldNotBe((0, 0));
        issue.Message.ShouldNotContain("TEST");
        issue.Message.ShouldNotContain("sample marker");
        result.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenACommittedManualLabel_WhenALaterOrdinaryFieldIsRefused_ThenTheLabelledOwnerSurvives()
    {
        var result = Map("""
            - name: fields
              with: { fhir: '$resource' }
              manual:
                - name: values
                  fhir:
                    - { path: meta.security.code, value: TEST }
                    - { path: unknown, value: example }
            """);

        Text(SingleResource(result), "meta", "security", "code").ShouldBe("TEST");
        result.Issues.ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Fact]
    public void GivenAWholeMetaWriteWithAFilter_WhenLoading_ThenTheTargetIsRejected()
    {
        DocumentReading.ReadModel(Indent("""
            - name: label
              with: { fhir: "$resource.meta.where(versionId='example')", value: TEST }
            """)).SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirPath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[0]")]
    [InlineData(".first()")]
    [InlineData(".tag[0]")]
    public void GivenAWholeMetaPayload_WhenLoading_ThenItIsNotAStructuralParent(string selector)
    {
        var mapping = $$"""
            - name: metadata
              with: { fhir: '$resource.meta{{selector}}', openehr: '$archetype/name' }
            """;

        DocumentReading.ReadModel(Indent(mapping)).SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirPath);
    }

    [Fact]
    public void GivenARelativeLabelBelowMeta_WhenItsTailAlsoMentionsMeta_ThenTheOwningResourceIsStillProtected()
    {
        DocumentReading.ReadModel(Indent("""
            - name: fields
              with: { fhir: '$resource.meta' }
              manual:
                - name: label
                  fhir:
                    - { path: "security.where(code='meta').code.", value: TEST }
            """)).SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirPath);
    }

    [Fact]
    public void GivenAnInlineEntry_WhenItsLabelTargetsTheBundleMeta_ThenTheLoadRejectsTheLabel()
    {
        // `$resource` inside an entry's reference.mappings is still the result Bundle, a placeholder that cannot carry meta.
        var load = FhirConnectRepository.Load([MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", """
            - name: entry
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Observation
                mappings:
                  - name: status
                    with: { fhir: '$fhirRoot.status', value: final }
                  - name: label
                    with: { fhir: '$resource.meta.security.code', value: TEST }
            """), Context("OBSERVATION.a", ["OBSERVATION.a"])]);

        AssertLabelRejected(load, "/mappings/0/reference/mappings/1/with/fhir");
    }

    [Fact]
    public void GivenAnInlineObservation_WhenAContainedMappingTargetsTheBundleLabel_ThenTheLoadRejectsTheLabel()
    {
        AssertLabelRejected(FhirConnectRepository.Load(NestedEntrySources(Label, depth: 1)),
            "/mappings/1/reference/mappings/1/reference/mappings/1/with/fhir");
    }

    [Fact]
    public void GivenTwoContainedLabels_WhenTheirSharedSourceIsUnresolved_ThenTheEntryIsWithheldOnce()
    {
        var result = MapNestedEntry("""
            - name: labels
              with: { fhir: '$fhirRoot', openehr: '$archetype/unknown' }
              manual:
                - name: codes
                  fhir:
                    - { path: '$fhirRoot.meta.security.system', value: 'urn:s' }
                    - { path: '$fhirRoot.meta.security.code', value: TEST }
            """, depth: 2);

        Text(SingleResource(result), "resourceType").ShouldBe("Patient");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.Count(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.MappingName == "labels").ShouldBe(1);
    }

    [Fact]
    public void GivenASlotBoundToAContainedResource_WhenItsCanonicalLabelFails_ThenItsTopLevelEntryIsWithheld()
    {
        var result = MapNestedEntry("""
            - name: label
              with: { fhir: '$resource.meta.security', value: TEST }
            """, depth: 1, throughSlot: true);

        var entries = Resources(result.Value.ShouldNotBeNull());
        entries.Select(e => Text(e, "resourceType")).ShouldBe(["Patient"]);

        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.Count(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(1);
    }

    [Fact]
    public void GivenACollectionLabelWithNoNarrowerOwner_WhenLoading_ThenTheLoadRejectsTheLabel()
    {
        var load = FhirConnectRepository.Load([MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", Label + "\n" + """
            - name: entry
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Observation
                mappings:
                  - name: status
                    with: { fhir: '$fhirRoot.status', value: final }
            """), Context("OBSERVATION.a", ["OBSERVATION.a"])]);

        AssertLabelRejected(load, "/mappings/0/with/fhir");
    }

    [Fact]
    public void GivenAConstantWithAnExplicitMatch_WhenItsChildCarriesALabel_ThenThatLabelIsNotSkipped()
    {
        var result = Map("""
            - name: marker
              with: { fhir: '$resource.code.text', openehr: '$archetype/name', value: example }
              followedBy:
                mappings:
            """ + "\n" + Indent(Label));

        Text(SingleResource(result), "meta", "security", "code").ShouldBe("TEST");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "The generated test cases must be reproducible.")]
    public void GivenGeneratedLabelTrees_WhenEvaluatingThem_ThenEveryEmittedResourceCarriesItsLabel(bool bundleStart)
    {
        var random = new Random(41076);
        for (var trial = 0; trial < 60; trial++)
        {
            var depth = random.Next(1, 6);
            var faultLevel = random.Next(depth);
            var fault = trial switch { 0 => 0, 1 => 5, _ => random.Next(6) };
            // Inside an inline entry $resource still addresses the collection, a placeholder whose metadata the loader
            // rejects; so in a Bundle start the label binds the entry's writer through $fhirRoot. The former binding draw
            // is kept so the remaining random choices, and so the generated trees, stay the same.
            if (bundleStart && trial >= 2)
            {
                _ = random.Next(3);
            }

            var tree = bundleStart ? Label.Replace("$resource", "$fhirRoot", StringComparison.Ordinal) : Label;
            if (fault == 5)
            {
                tree = tree.Replace("value: TEST", "value: 'bad  code'", StringComparison.Ordinal);
            }

            for (var level = 0; level < depth; level++)
            {
                var (target, source, condition) = (faultLevel == level ? fault : 0) switch
                {
                    1 => ("$resource", "$archetype/unknown", ""),
                    2 => ("$resource", "$archetype", "  openehrCondition: { targetRoot: '$archetype', targetAttribute: 'unknown', operator: 'empty' }\n"),
                    3 => ("$resource", "$archetype/name", ""),
                    _ => ("$resource", "$archetype", ""),
                };
                var root = bundleStart ? "$fhirRoot" : "$resource";
                target = target.Replace("$resource", root, StringComparison.Ordinal);
                var children = random.Next(2) == 0 ? tree : $"- name: sibling\n  type: NONE\n  with: {{ fhir: '{root}.code' }}\n" + tree;
                if (level == faultLevel && fault == 4)
                {
                    children = "- name: refused\n  with: { fhir: '$fhirRoot.unknown', value: example }\n" + children;
                }
                tree = $"- name: frame{level}\n  with: {{ fhir: '{target}', openehr: '{source}' }}\n{condition}  followedBy:\n    mappings:\n" + Indent(children);
            }

            var converter = new StubConverter(new ConversionResult<FhirValue>(new FhirValue("string", Ignixa.Abstractions.FhirVersion.R4,
                JsonValue.Create("example"), null), Fidelity.Lossy, [new ConversionIssue("value", ConversionIssueSeverity.Warning, null, "partial conversion")]));
            if (bundleStart)
            {
                var containedDepth = random.Next(1, 4);
                var literalId = random.Next(1, containedDepth + 2);
                var targetCount = random.Next(2, 5);
                var aliasCount = random.Next(2, 5);
                const string CrossEntry = """
                    - name: ownerReference
                      with: { fhir: "$fhirRoot.extension.where(url='urn:test:owner').value.ofType(Reference)" }
                      manual:
                        - name: fields
                          fhir:
                            - { path: reference, value: 'Observation/export' }
                            - { path: display, value: 'sample display' }
                    """;
                var bundle = MapNestedEntry(tree, containedDepth, converter, literalId: literalId,
                    siblingMappings: ReplacementHistory(targetCount, aliasCount) + "\n" + CrossEntry);
                var entries = Resources(bundle.Value.ShouldNotBeNull());
                var patient = entries.Single(e => Text(e, "resourceType") == "Patient");
                Text(Items(patient, "contained").ShouldHaveSingleItem(), "id").ShouldBe($"{targetCount}");
                Text(patient, "managingOrganization", "reference").ShouldBe($"#{targetCount}");
                var aliases = Items(patient, "generalPractitioner");
                aliases.Count.ShouldBe(aliasCount);
                aliases.ShouldAllBe(r => (string?)r["reference"] == $"#{targetCount}" && (string?)r["display"] == $"alias-{targetCount}");
                bundle.Fidelity.ShouldBe(Fidelity.Unmapped);
                bundle.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.MappingName!.StartsWith("history", StringComparison.Ordinal)).ShouldBe((targetCount - 1) * (aliasCount + 1));
                var ownerSurvives = fault == 0;
                patient.ContainsKey("extension").ShouldBe(ownerSurvives);
                bundle.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.MappingName == "ownerReference").ShouldBe(ownerSurvives ? 0 : 1);
                if (ownerSurvives)
                {
                    Text(patient, "extension", "valueReference", "reference").ShouldBe("Observation/export");
                    var owner = entries.Single(e => Text(e, "resourceType") == "Observation");
                    Items(owner, "contained").Count.ShouldBe(containedDepth);
                    owner["meta"]!["security"]!.ToJsonString().ShouldBe("""[{"code":"TEST"}]""");
                    var targetEmitted = Items(owner, "contained").Any(c => Text(c, "id") == $"{literalId}");
                    owner.ContainsKey("focus").ShouldBe(targetEmitted);
                    if (targetEmitted)
                    {
                        Text(owner, "focus", "reference").ShouldBe($"#{literalId}");
                    }
                }
                else
                {
                    entries.Count.ShouldBe(1);
                }

                if (fault != 0)
                {
                    bundle.Fidelity.ShouldBe(Fidelity.Unmapped);
                    bundle.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
                }

                continue;
            }

            var result = Map(tree, converter);
            if (fault == 0)
            {
                SingleResource(result)["meta"]!["security"]!.ToJsonString().ShouldBe("""[{"code":"TEST"}]""");
            }
            else
            {
                AssertWithheld(result);
            }
        }
    }

    private static string Indent(string tree) => "      " + tree.Replace("\n", "\n      ", StringComparison.Ordinal);

    private static string ReplacementHistory(int targets, int aliases)
    {
        List<string> mappings = [];
        for (var ordinal = 1; ordinal <= targets; ordinal++)
        {
            mappings.Add($$"""
                - name: historyLink{{ordinal}}
                  with: { fhir: '$fhirRoot.managingOrganization' }
                  reference:
                    resourceType: Organization
                    mappings:
                      - name: active
                        with: { fhir: '$fhirRoot.active', value: 'true' }
                """);
            for (var alias = 0; alias < aliases; alias++)
            {
                mappings.Add($$"""
                    - name: historyAlias{{ordinal}}x{{alias}}
                      with: { fhir: '$fhirRoot.generalPractitioner' }
                      manual:
                        - name: fields
                          fhir:
                            - { path: reference, value: '#{{ordinal}}' }
                            - { path: display, value: 'alias-{{ordinal}}' }
                    """);
            }
        }

        return string.Join("\n", mappings);
    }

    private static FhirConnectResult<JsonObject> MapNestedEntry(string leaf, int depth, IDataTypeConverter? converter = null, bool throughSlot = false, int? literalId = null, string? siblingMappings = null)
    {
        var sources = NestedEntrySources(leaf, depth, throughSlot, literalId, siblingMappings);
        var repository = Load(sources);
        var context = siblingMappings is null ? null : new ToFhirContext
        {
            ResourceIdProvider = request => request.MappingName.EndsWith("/entry", StringComparison.Ordinal) ? new ResourceIdentity("export", null) : null,
        };
        return Run(repository, TestComposition(Observation()), context, converter);
    }

    /// <summary>A Bundle start whose second entry nests <paramref name="leaf"/> <paramref name="depth"/> contained references deep.</summary>
    private static FhirConnectSource[] NestedEntrySources(string leaf, int depth, bool throughSlot = false, int? literalId = null, string? siblingMappings = null)
    {
        var relativeStatus = Status.Replace("$resource", "$fhirRoot", StringComparison.Ordinal);
        var mappings = relativeStatus + (throughSlot ? "- name: slot\n  with: { fhir: '$fhirRoot' }\n  slotArchetype: OBSERVATION.slot" : leaf);
        for (var level = 0; level < depth; level++)
        {
            mappings = relativeStatus
                + "- name: child\n  with: { fhir: '$fhirRoot.derivedFrom' }\n  reference:\n    resourceType: Observation\n    mappings:\n" + Indent(mappings);
        }

        if (literalId is not null)
        {
            mappings += "\n" + $$"""
                - name: literal
                  with: { fhir: '$fhirRoot.focus' }
                  manual:
                    - name: fields
                      fhir:
                        - { path: reference, value: '#{{literalId}}' }
                        - { path: display, value: 'sample display' }
                """;
        }

        var model = """
            - name: unaffected
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Patient
                mappings:
                  - name: active
                    with: { fhir: '$fhirRoot.active', value: 'true' }
            """ + (siblingMappings is null ? "" : "\n" + Indent(siblingMappings)) + "\n" + """
            - name: entry
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Observation
                mappings:
            """ + "\n" + Indent(mappings);
        var start = MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", model);
        return throughSlot
            ? [start, MapModel("OBSERVATION.slot", ObservationArchetype, "Observation", leaf), Context("OBSERVATION.a", ["OBSERVATION.a", "OBSERVATION.slot"])]
            : [start, Context("OBSERVATION.a", ["OBSERVATION.a"])];
    }

    private static FhirConnectResult<JsonObject> Map(string tree, IDataTypeConverter? converter = null) =>
        Run(Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + tree), Context("OBSERVATION.a", ["OBSERVATION.a"])),
            TestComposition(Observation()), converter: converter);

    private static void AssertLabelRejected(FhirConnectLoadResult load, string pointer)
    {
        var issue = load.Issues.ShouldHaveSingleItem(string.Join("\n", load.Issues));
        (issue.Severity, issue.Code, issue.File, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "maps/OBSERVATION.a.yml", pointer));
        issue.Line.ShouldBeGreaterThan(0);
        load.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }

    private static void AssertWithheld(FhirConnectResult<JsonObject> result)
    {
        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
        issue.OpenEhrPath.ShouldNotBeNullOrEmpty();
        issue.Message.ShouldNotContain("TEST");
    }
}
