// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>The conversion result: fatal problems, unresolved paths, issue attribution, ids, determinism and cancellation.</summary>
public class EngineResultTests
{
    private const string NoteMapping = """
        - name: "note"
          with:
            fhir: "$resource.code.text"
            openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
        """;

    [Fact]
    public void GivenR5ConversionOptions_WhenMapping_ThenOneFatalIssueIsReturnedBeforeAnyProviderOrConverterCall()
    {
        var idCalls = 0;
        var context = new ToFhirContext
        {
            ConversionOptions = new ConversionOptions { FhirVersion = Ignixa.Abstractions.FhirVersion.R5 },
            ResourceIdProvider = _ => { idCalls++; return null; },
        };
        var converter = new StubConverter(new ConversionResult<FhirValue>(
            new FhirValue("string", Ignixa.Abstractions.FhirVersion.R5, JsonValue.Create("converted"), null), Fidelity.Lossless, []));

        var result = Run(SplitRepository(), TwoNotes(), context, converter);

        result.Value.ShouldBeNull();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code).ShouldBe((FhirConnectIssueSeverity.Fatal, "unsupported-fhir-version"));
        idCalls.ShouldBe(0);
        converter.Requests.ShouldBeEmpty();
    }

    [Fact]
    public void GivenATemplateNoRootContextMaps_WhenMapping_ThenTheResultHasNoValueAndOneFatalIssue()
    {
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", NoteMapping), Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = new FhirConnectEngine(repository).ToFhir(Note("x"), "unknown-template", new ToFhirContext());

        result.Value.ShouldBeNull();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.TemplateNotFound));
    }

    [Fact]
    public void GivenATemplateMappedByTwoRootContexts_WhenMapping_ThenTheAmbiguityIsFatal()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", NoteMapping),
            Context("OBSERVATION.a", ["OBSERVATION.a"], name: "T1", templateId: "T"),
            Context("OBSERVATION.a", ["OBSERVATION.a"], name: "T2", templateId: "T"));

        var result = Run(repository, Note("x"));

        result.Value.ShouldBeNull();
        result.Issues.ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.AmbiguousTemplate);
    }

    [Fact]
    public void GivenAStartModelWhoseStructureDefinitionIsNoResource_WhenMapping_ThenTheResultHasNoValue()
    {
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "NotAResource", NoteMapping), Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Note("x"));

        result.Value.ShouldBeNull();
        result.Issues.ShouldHaveSingleItem().Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
    }

    [Theory]
    [InlineData("$archetype/data[at0001]/nosuch[at0002]", "the openEHR path names the RM attribute 'nosuch'")]
    [InlineData("$archetype/data[at0001", "the openEHR path does not parse")]
    [InlineData("$elsewhere/data", "the openEHR path does not parse")]
    public void GivenAnOpenEhrPathThatCannotBeEvaluated_WhenMapping_ThenAnUnresolvedPathIssueNamesTheMappingFileLineAndBothPaths(string openEhrPath, string message)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "broken"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "{{openEhrPath}}"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Note("x"));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.MappingName, issue.File, issue.Line).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, "broken", "maps/OBSERVATION.a.yml", 14));
        (issue.OpenEhrPath, issue.FhirPath).ShouldBe((openEhrPath, "$resource.code.text"));
        issue.Message.ShouldContain(message);
    }

    [Theory]
    [InlineData("$resource.code..text")]
    [InlineData("$resource.code.text.")]
    [InlineData("$resource..code.text")]
    [InlineData(".code.text")]
    public void GivenAFhirPathWithAnEmptySegment_WhenMapping_ThenItIsAFhirPathIssueAndNothingIsWritten(string fhirPath)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "broken"
                  with:
                    fhir: "{{fhirPath}}"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Note("x"));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirPath, "broken", fhirPath));
        issue.OpenEhrPath.ShouldBe("/content[openEHR-EHR-OBSERVATION.test.v1][1]/data[at0001]/events[at0002][1]/data[at0003]/items[at0004][1]");
        issue.Message.ShouldContain("empty segment");
    }

    [Fact]
    public void GivenAPathThatOnlyFindsNoData_WhenMapping_ThenNothingIsReported()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "absent"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]/value/defining_code/code_string"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        Run(repository, Note("x")).Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]/valu", "valu")]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]/value/defining_code/code", "code")]
    [InlineData("$archetype/protocol[at0010]/itemz[at0011]", "itemz")]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]/items[at0100]/magnitudes", "magnitudes")]
    public void GivenAnRmAttributeNameNoTypeOnThePathHas_WhenTheDataIsAbsent_ThenItIsStillAnUnresolvedPathIssue(string openEhrPath, string attribute)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "broken"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "{{openEhrPath}}"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Note("x"));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.Line, issue.OpenEhrPath).ShouldBe((FhirConnectIssueCodes.UnresolvedPath, "broken", 14, openEhrPath));
        issue.Message.ShouldContain($"names the RM attribute '{attribute}'");
    }

    [Fact]
    public void GivenADuplicateFullUrlFoundWhenTheBundleIsBuilt_WhenMapping_ThenTheIssueKeepsTheMappingNameAndOpenEhrPath()
    {
        var context = new ToFhirContext { ResourceIdProvider = _ => new ResourceIdentity("obs", "https://fhir.example.org/Observation/obs") };

        var result = Run(SplitRepository(), TwoNotes(), context);

        var issue = result.Issues.ShouldHaveSingleItem();
        issue.Message.ShouldContain("another entry already has this fullUrl");
        (issue.MappingName, issue.OpenEhrPath, issue.FhirPath).ShouldBe(
            ("OBSERVATION.a", "/content[openEHR-EHR-OBSERVATION.test.v1][1]/data[at0001]/events[at0002][2]", "Bundle.entry.fullUrl"));
    }

    [Fact]
    public void GivenAWriterRefusal_WhenMapping_ThenTheIssueIsAttributedToTheMappingAndTheOpenEhrOccurrenceAndTheResultIsLossy()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "wrong"
                  with:
                    fhir: "$resource.noSuchElement"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Note("x"));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath, issue.File, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirSchema, "wrong", "Observation.noSuchElement", "maps/OBSERVATION.a.yml", 14));
        issue.OpenEhrPath.ShouldBe("/content[openEHR-EHR-OBSERVATION.test.v1][1]/data[at0001]/events[at0002][1]/data[at0003]/items[at0004][1]");
        result.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenACastToTheReferencedResourceTypeOnAReference_WhenMapping_ThenTheWritersRefusalIsSurfacedNotTreatedAsATargetCast()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "performer"
                  with:
                    fhir: "$resource.performer.as(Organization).display"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Note("Lab Berlin"));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirSchema, "performer", "Observation.performer.as(Organization)"));
        issue.Message.ShouldContain("'Organization' is not a type of 'performer'");
    }

    [Fact]
    public void GivenAResourceIdProvider_WhenMapping_ThenEachResourceGetsItsIdAndAUuidGetsAUrnFullUrl()
    {
        List<ResourceIdRequest> requests = [];
        var context = new ToFhirContext
        {
            ResourceIdProvider = request =>
            {
                requests.Add(request);
                return new ResourceIdentity(requests.Count == 1 ? "1c9f2c34-1f58-4c8b-9d2e-6a2f1f0b8e71" : "plain-id", null);
            },
        };

        var bundle = Run(SplitRepository(), TwoNotes(), context).Value.ShouldNotBeNull();

        bundle["entry"]!.ToJsonString().ShouldBe("""
            [{"fullUrl":"urn:uuid:1c9f2c34-1f58-4c8b-9d2e-6a2f1f0b8e71","resource":{"resourceType":"Observation","id":"1c9f2c34-1f58-4c8b-9d2e-6a2f1f0b8e71","code":{"text":"first"}}},{"resource":{"resourceType":"Observation","id":"plain-id","code":{"text":"second"}}}]
            """);
        requests.ShouldBe(
        [
            new ResourceIdRequest(CompositionUid, "T/OBSERVATION.a/", "/content[openEHR-EHR-OBSERVATION.test.v1][1]/data[at0001]/events[at0002][1]#1"),
            new ResourceIdRequest(CompositionUid, "T/OBSERVATION.a/", "/content[openEHR-EHR-OBSERVATION.test.v1][1]/data[at0001]/events[at0002][2]#1"),
        ]);
    }

    [Fact]
    public void GivenAResourceIdProviderWithAFullUrlOrNoIdentity_WhenMapping_ThenTheCallersFullUrlIsUsedAndNullMeansNoId()
    {
        var context = new ToFhirContext
        {
            ResourceIdProvider = request => request.OccurrenceKey.EndsWith("[1]#1", StringComparison.Ordinal)
                ? new ResourceIdentity("obs-1", "https://fhir.example.org/Observation/obs-1")
                : null,
        };

        var bundle = Run(SplitRepository(), TwoNotes(), context).Value.ShouldNotBeNull();

        bundle["entry"]!.ToJsonString().ShouldBe("""
            [{"fullUrl":"https://fhir.example.org/Observation/obs-1","resource":{"resourceType":"Observation","id":"obs-1","code":{"text":"first"}}},{"resource":{"resourceType":"Observation","code":{"text":"second"}}}]
            """);
    }

    [Fact]
    public void GivenAVersionUid_WhenRequestingResourceIds_ThenTheObjectIdPartIsAvailableWithoutLosingTheFullUid()
    {
        var composition = TwoNotes();
        const string Version = "1.2.840.113556.1.4::example.org::3.1.2";
        composition.Uid!.Value = Version;
        List<ResourceIdRequest> requests = [];
        var context = new ToFhirContext { ResourceIdProvider = request => { requests.Add(request); return null; } };

        Run(SplitRepository(), composition, context);

        requests.Count.ShouldBe(2);
        requests.ShouldAllBe(request => request.VersionedObjectUid == "1.2.840.113556.1.4" && request.CompositionUid == Version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515")]
    [InlineData("1.2.840::example.org::invalid")]
    public void GivenNoParsableVersionUid_WhenRequestingResourceIds_ThenThereIsNoVersionedObjectUid(string? uid)
    {
        var composition = TwoNotes();
        composition.Uid = uid is null ? null : new Ignixa.OpenEhr.Rm.HierObjectId { Value = uid };
        List<ResourceIdRequest> requests = [];
        var context = new ToFhirContext { ResourceIdProvider = request => { requests.Add(request); return null; } };

        Run(SplitRepository(), composition, context);

        requests.Count.ShouldBe(2);
        requests.ShouldAllBe(request => request.VersionedObjectUid == null && request.CompositionUid == uid);
    }

    [Fact]
    public void GivenSameNamedEntryMappingsInvokedAtTheSameSource_WhenHashingRequests_ThenIdsAreDistinctAndRepeatable()
    {
        var repository = Load(
            MapModel("COMPOSITION.p", CompositionArchetype, "Bundle", """
                - name: outer.group
                  with:
                    openehr: "$composition/content/data/events"
                    fhir: "$resource.entry.resource"
                  reference:
                    resourceType: Observation
                    mappings:
                      - name: entry
                        with:
                          fhir: "$resource.entry.resource"
                          openehr: "$composition"
                        reference:
                          resourceType: Observation
                          mappings:
                            - name: status
                              with: { fhir: "$fhirRoot.status", value: final }
                      - name: status
                        with: { fhir: "$fhirRoot.status", value: final }
                  followedBy:
                    mappings:
                      - name: entry
                        with:
                          fhir: "$resource.entry.resource"
                          openehr: "$composition"
                        reference:
                          resourceType: Observation
                          mappings:
                            - name: status
                              with: { fhir: "$fhirRoot.status", value: final }
                """),
            Context("COMPOSITION.p", ["COMPOSITION.p"]));
        List<ResourceIdRequest> requests = [];
        var context = new ToFhirContext
        {
            ResourceIdProvider = request =>
            {
                requests.Add(request);
                var bytes = System.Text.Encoding.UTF8.GetBytes($"{request.VersionedObjectUid.ShouldNotBeNull()}|{request.MappingName}|{request.OccurrenceKey}");
                return new ResourceIdentity(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), null);
            },
        };

        var first = Run(repository, TwoNotes(), context);

        var bundle = first.Value.ShouldNotBeNull();
        var ids = Resources(bundle).Select(resource => (string?)resource["id"]).ToArray();
        ids.Length.ShouldBe(6);
        ids.Distinct().Count().ShouldBe(6);
        requests.Where(request => request.OccurrenceKey.StartsWith("/#", StringComparison.Ordinal))
            .Select(request => (request.MappingName, request.OccurrenceKey)).ShouldBe(
            [
                ("T/COMPOSITION.p/outer%2Egroup.reference.entry", "/#1"),
                ("T/COMPOSITION.p/outer%2Egroup.followedBy.entry", "/#1"),
                ("T/COMPOSITION.p/outer%2Egroup.reference.entry", "/#2"),
                ("T/COMPOSITION.p/outer%2Egroup.followedBy.entry", "/#2"),
            ]);
        first.Issues.ShouldBeEmpty();
        var revision = TwoNotes();
        revision.Uid!.Value = "8849182c-82ad-4088-a07f-48ead4180515::test.example::2";
        var revisedBundle = Run(repository, revision, context).Value.ShouldNotBeNull();
        Resources(revisedBundle).Select(resource => (string?)resource["id"]).ShouldBe(ids);
        revisedBundle.ToJsonString().ShouldBe(bundle.ToJsonString());
        requests.TakeLast(6).ShouldAllBe(request => request.CompositionUid == revision.Uid.Value);
    }

    [Fact]
    public void GivenIdenticallyNamedSiblingEntries_WhenRequestingIds_ThenTheirQualifiedPathsAreDistinct()
    {
        const string Entry = """
            - name: entry
              with: { fhir: "$resource.entry.resource", openehr: "$composition" }
              reference:
                resourceType: Observation
                mappings:
                  - name: status
                    with: { fhir: "$fhirRoot.status", value: final }
            """;
        var repository = Load(MapModel("COMPOSITION.p", CompositionArchetype, "Bundle", Entry + "\n" + Entry),
            Context("COMPOSITION.p", ["COMPOSITION.p"]));
        List<ResourceIdRequest> requests = [];
        var context = new ToFhirContext { ResourceIdProvider = request => { requests.Add(request); return null; } };

        var result = Run(repository, TwoNotes(), context);

        requests.ShouldBe([
            new ResourceIdRequest(CompositionUid, "T/COMPOSITION.p/entry", "/#1"),
            new ResourceIdRequest(CompositionUid, "T/COMPOSITION.p/entry[2]", "/#1"),
        ]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheSameInput_WhenMappingTwice_ThenTheOutputIsIdentical()
    {
        var context = new ToFhirContext { ResourceIdProvider = request => new ResourceIdentity(request.OccurrenceKey.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), null) };

        var first = Run(SplitRepository(), TwoNotes(), context);
        var second = Run(SplitRepository(), TwoNotes(), context);

        first.Value.ShouldNotBeNull().ToJsonString().ShouldBe(second.Value.ShouldNotBeNull().ToJsonString());
        first.Issues.ShouldBe(second.Issues);
    }

    [Fact]
    public void GivenACancelledToken_WhenMapping_ThenTheConversionIsCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Should.Throw<OperationCanceledException>(() => Run(SplitRepository(), TwoNotes(), new ToFhirContext { CancellationToken = cancellation.Token }));
    }

    [Fact]
    public void GivenATokenCancelledAfterTheFirstResource_WhenMapping_ThenItIsCheckedBeforeTheNextResource()
    {
        using var cancellation = new CancellationTokenSource();
        var context = new ToFhirContext
        {
            CancellationToken = cancellation.Token,
            ResourceIdProvider = _ =>
            {
                cancellation.Cancel();
                return null;
            },
        };

        Should.Throw<OperationCanceledException>(() => Run(SplitRepository(), TwoNotes(), context));
    }

    [Fact]
    public void GivenInconsistentValuesFidelitiesAndIssues_WhenConstructingAResult_ThenTheConstructorRefusesThem()
    {
        var warning = new FhirConnectIssue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.DataType, "m", "f", 1, 1, string.Empty);
        var fatal = warning with { Severity = FhirConnectIssueSeverity.Fatal };
        var value = new JsonObject();

        Should.Throw<ArgumentException>(() => new FhirConnectResult<JsonObject>(value, Fidelity.Lossless, [warning]));
        Should.Throw<ArgumentException>(() => new FhirConnectResult<JsonObject>(value, Fidelity.Lossy, []));
        Should.Throw<ArgumentException>(() => new FhirConnectResult<JsonObject>(value, Fidelity.Unmapped, [fatal]));
        Should.Throw<ArgumentException>(() => new FhirConnectResult<JsonObject>(null, Fidelity.Lossy, [fatal]));
        Should.Throw<ArgumentException>(() => new FhirConnectResult<JsonObject>(null, Fidelity.Unmapped, [warning]));
        new FhirConnectResult<JsonObject>(null, Fidelity.Unmapped, [fatal]).Value.ShouldBeNull();
        new FhirConnectResult<JsonObject>(value, Fidelity.Unmapped, [warning]).Value.ShouldBe(value);
        new FhirConnectResult<JsonObject>(value, Fidelity.Lossless, []).Issues.ShouldBeEmpty();
    }

    private static FhirConnectRepository SplitRepository() => Load(
        MapModel("OBSERVATION.a", ObservationArchetype, "Observation", NoteMapping, """
            preprocessor:
              hierarchy:
                with:
                  fhir: "$resource"
                  openehr: "$archetype/data[at0001]/events[at0002]"
                split:
                  fhir:
                    create: "resource"
            """),
        Context("OBSERVATION.a", ["OBSERVATION.a"]));

    private static Ignixa.OpenEhr.Rm.Composition Note(string text) =>
        TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText(text)))));

    private static Ignixa.OpenEhr.Rm.Composition TwoNotes() => TestComposition(Observation(
        Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first"))),
        Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second")))));
}
