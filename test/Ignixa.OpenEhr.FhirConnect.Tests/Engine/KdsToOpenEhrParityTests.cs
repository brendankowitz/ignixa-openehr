// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The KDS MII toOpenEHR acceptance case (design §5): the ten <c>DiagnosticReport-mii-…</c> inputs of openFHIR's
/// toOpenEHR fixtures, each mapped with the ported KDS Laborbericht set and fixed caller metadata, compared strictly with
/// its same-patient <c>Composition-mii-…</c> golden except for <see cref="KdsToOpenEhrParityExceptions.Approved"/> (DECISIONS
/// p11 D5, families N1 to N4). The aggregate pair <c>KDS_Laborbericht_bundle.json</c> is the named Appendix B exception (F104);
/// its rejection is pinned by ToOpenEhrSmokeTests, not here.
/// </summary>
/// <remarks>
/// Both sides are canonical RM JSON (<see cref="OpenEhrJson"/>), compared by <see cref="SemanticJson"/> with ordered arrays
/// and exact numbers. Nothing is normalized (no time-zone, array order or version rewriting), and nothing is masked by
/// pattern. No golden value ever feeds the mapping.
/// </remarks>
public class KdsToOpenEhrParityTests
{
    private const string Inputs = "vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/input/";
    private const string Goldens = "vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/output/";
    private const string Analyte = "openEHR-EHR-CLUSTER.laboratory_test_analyte.v1";
    private const string EventData = "/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]/data[at0001]/events[at0002]/data[at0003]";
    private const string SpecimenCluster = EventData + "/items[openEHR-EHR-CLUSTER.specimen.v1]";
    private const string AnalyteCluster = EventData + "/items[" + Analyte + "]";

    private static readonly OperationalTemplate KdsTemplate = Template(KdsOpt);
    private static readonly TemplateValidationOptions LexicalOnly = new() { ValueSetMembershipPolicy = ValueSetMembershipPolicy.LexicalOnly };
    private static readonly ConcurrentDictionary<int, Mapped> Mappings = new();

    /// <summary>
    /// The F125, mapping-typo, participation and N4 diagnostics that make every one of the ten results Unmapped, with their
    /// F130 category: the typo, the undeclared participations and the same-id at0041 alternatives are configuration (no
    /// source can satisfy them); the F125 refusal and the event-time conflict are about the source's values.
    /// </summary>
    private static readonly string[] UnmappedContributors =
    [
        // F125 (Merlin): Identifier into DV_TEXT is refused as a fatal data-type issue; the child mapping writes the same value, so no JSON differs.
        "SourceData|data-type|berichtIdParent|/context/other_context[at0001]/items[at0002]|Identifier",
        // D3: the ported mappings spell the performer's path "$composition/perfomer", in two models.
        "Configuration|unresolved-path|performer|/perfomer|",
        "Configuration|unresolved-path|performer|/perfomer|",
        // The OPT declares no participations, and the builder writes no undeclared optional structure (three mappings).
        "Configuration|unsupported-construct|participations|/context/participations|",
        "Configuration|unsupported-construct|participations|/context/participations|",
        "Configuration|unsupported-construct|otherParticipants|/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]/other_participations|",
        // N4 (F135): the same-id at0041 ELEMENT alternatives; reported once, however many specimens there are.
        // Upstream maps both effective and issued to the event time; the first is kept and the second is refused as an
        // openehr-conflict, which is Unmapped (patient 1's two times are equal, so it has none).
        "Configuration|unsupported-construct|statusSSS|/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]/data[at0001]/events[at0002]/data[at0003]/items[openEHR-EHR-CLUSTER.specimen.v1]/items[at0041]|",
    ];

    private const string IssuedEventTimeConflict = "SourceData|openehr-conflict|issued|/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]/data[at0001]/events[at0002]/time|";

    /// <summary>The only issue codes a KDS result carries; any other code (a withheld resource, a template-constraint finding) is new.</summary>
    private static readonly string[] KnownCodes =
    [
        FhirConnectIssueCodes.DataType,
        FhirConnectIssueCodes.OpenEhrConflict,
        FhirConnectIssueCodes.UndeclaredMember,
        FhirConnectIssueCodes.UnmappedSource,
        FhirConnectIssueCodes.UnresolvedPath,
        FhirConnectIssueCodes.UnsupportedConstruct,
    ];

    public static TheoryData<int> Patients() => [.. Enumerable.Range(1, 10)];

    [Theory]
    [MemberData(nameof(Patients))]
    public void GivenAKdsGolden_WhenValidatedIndependentlyAgainstTheOpt_ThenItHasNoFindings(int patient)
    {
        var findings = TemplateValidator.Validate(OpenEhrJson.Deserialize<Composition>(File.ReadAllText(RepoRoot.Combine(Golden(patient)))), KdsTemplate, LexicalOnly);

        findings.ShouldBeEmpty(string.Join("\n", findings));
    }

    [Theory]
    [MemberData(nameof(Patients))]
    public void GivenAKdsInput_WhenMappingToOpenEhr_ThenACompositionIsBuiltThatValidatesIndependentlyAgainstTheOpt(int patient)
    {
        var mapped = Map(patient);

        var composition = mapped.Result.Value.ShouldNotBeNull(string.Join("\n", mapped.Result.Issues));
        var findings = TemplateValidator.Validate(composition, KdsTemplate, LexicalOnly);
        findings.ShouldBeEmpty(string.Join("\n", findings));
    }

    [Theory]
    [MemberData(nameof(Patients))]
    public void GivenAKdsInput_WhenMappingToOpenEhr_ThenTheCompositionEqualsTheGoldenExceptForTheApprovedDifferences(int patient)
    {
        var unexpected = Differences(patient).Where(difference => !KdsToOpenEhrParityExceptions.Approved.Any(exception => exception.Matches(patient, difference))).ToList();

        unexpected.ShouldBeEmpty($"{unexpected.Count} unexpected difference(s) from patient {patient}'s golden:\n" + string.Join("\n", unexpected));
    }

    [Theory]
    [MemberData(nameof(Patients))]
    public void GivenTheApprovedExceptionsOfAPatient_WhenMappingToOpenEhr_ThenEachStillOccurs(int patient)
    {
        var differences = Differences(patient);

        var stale = KdsToOpenEhrParityExceptions.Approved.Where(exception => exception.Patient == patient && !differences.Any(difference => exception.Matches(patient, difference))).ToList();

        stale.ShouldBeEmpty("stale exception(s) for patient " + patient + ":\n" + string.Join("\n", stale.Select(exception => $"{exception.Family} {exception.Pointer}")));
    }

    [Fact]
    public void GivenTheApprovedExceptions_WhenListed_ThenEachIsOneOfTheFourFamiliesOfAnExistingPatientAndNoneRepeats()
    {
        var approved = KdsToOpenEhrParityExceptions.Approved;

        approved.ShouldAllBe(exception => KdsToOpenEhrParityExceptions.Families.Contains(exception.Family));
        approved.ShouldAllBe(exception => exception.Patient >= 1 && exception.Patient <= 10);
        approved.GroupBy(exception => (exception.Patient, exception.Pointer)).Where(group => group.Count() > 1).ShouldBeEmpty();
        KdsToOpenEhrParityExceptions.Families.ShouldBe(["N1", "N2", "N3", "N4"]);
    }

    [Fact]
    public void GivenAnN4Exception_WhenTheReportedPayloadHasItsMembersReordered_ThenItStillMatchesButAChangedValueOrAJsonNullDoesNot()
    {
        var n4 = KdsToOpenEhrParityExceptions.Approved.First(exception => exception.Family == KdsToOpenEhrParityExceptions.N4 && exception.Patient == 1);
        var payload = JsonNode.Parse(n4.Expected)!.AsObject();
        var reordered = new JsonObject();
        foreach (var (name, value) in payload.Reverse())
        {
            reordered[name] = value!.DeepClone();
        }

        reordered.ToJsonString().ShouldNotBe(n4.Expected, "the fixture must change the member order");
        n4.Matches(1, new JsonDifference(n4.Pointer, reordered.ToJsonString(), null)).ShouldBeTrue();
        n4.Matches(1, new JsonDifference(n4.Pointer, n4.Expected.Replace("at0062", "at0063", StringComparison.Ordinal), null)).ShouldBeFalse();
        n4.Matches(1, new JsonDifference(n4.Pointer, n4.Expected, "null")).ShouldBeFalse("a JSON null is not an absent node");
        n4.Matches(2, new JsonDifference(n4.Pointer, n4.Expected, null)).ShouldBeFalse("the patient is part of the identity");
        n4.Matches(1, new JsonDifference(n4.Pointer + "/0", n4.Expected, null)).ShouldBeFalse("the pointer is exact");
    }

    [Theory]
    [MemberData(nameof(Patients))]
    public void GivenAKdsInput_WhenMappingToOpenEhr_ThenEachAnalyteClusterIsItsOwnObservationInResultOrder(int patient)
    {
        // Verified against the source Bundle, never the golden: result[i] -> Observation -> code, value and specimen id.
        var source = Source(patient);
        var report = source.Resources["DiagnosticReport"].Single();
        var observations = report["result"]!.AsArray().Select(result => source.Resolve(result!["reference"]!.GetValue<string>())).ToList();
        var clusters = Items(Map(patient).Actual).Where(item => item["archetype_node_id"]!.GetValue<string>() == Analyte).ToList();

        clusters.Count.ShouldBe(observations.Count);
        observations.Count.ShouldBe(patient switch { 1 => 6, 2 => 4, _ => 3 });
        for (var index = 0; index < observations.Count; index++)
        {
            var observation = observations[index];
            var cluster = clusters[index];

            Element(cluster, "at0024")["value"]!["defining_code"]!["code_string"]!.GetValue<string>().ShouldBe(observation["code"]!["coding"]![0]!["code"]!.GetValue<string>(), $"analyte {index} code");
            var measurement = Element(cluster, "at0001");
            if (observation["valueQuantity"]?["value"] is { } expectedValue)
            {
                ExactNumber.Parse(measurement["value"]!["magnitude"]!.ToJsonString()).ShouldBe(ExactNumber.Parse(expectedValue.ToJsonString()), $"analyte {index} value");
            }
            else
            {
                observation["dataAbsentReason"].ShouldNotBeNull($"analyte {index} has neither a value nor a data absent reason");
                measurement.ContainsKey("value").ShouldBeFalse($"analyte {index} value");
                measurement["null_flavour"].ShouldNotBeNull($"analyte {index} null flavour");
            }

            var specimenId = observation["specimen"] is { } specimen ? source.Resolve(specimen["reference"]!.GetValue<string>())["identifier"]![0]!["value"]!.GetValue<string>() : null;
            var probeId = cluster["items"]!.AsArray().SingleOrDefault(item => item!["archetype_node_id"]!.GetValue<string>() == "at0026");
            probeId?["value"]!["id"]!.GetValue<string>().ShouldBe(specimenId, $"analyte {index} specimen id");
            (probeId is null).ShouldBe(specimenId is null, $"analyte {index} specimen id presence");
        }
    }

    [Theory]
    [MemberData(nameof(Patients))]
    public void GivenAKdsInput_WhenMappingToOpenEhr_ThenEachDroppedSnomedEditionVersionIsReportedAsAPositionedLossyWarning(int patient)
    {
        // N2 (F134): the golden carries the SNOMED edition date in terminology_id and the engine does not. The loss must stay
        // reported, once per N2 difference, by converter path, severity and mapping and source position; no message text.
        var issues = Map(patient).Result.Issues.Where(issue => issue.DataTypeIssue?.Path == "Coding.version").ToList();

        issues.ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.DataType && issue.Severity == FhirConnectIssueSeverity.Warning
            && issue.DataTypeIssue!.Severity == ConversionIssueSeverity.Warning);
        issues.Select(issue => $"{issue.MappingName}|{issue.FhirPath}|{issue.OpenEhrPath}").ShouldBe(DroppedVersionWarnings(patient), ignoreOrder: true);
        issues.Count.ShouldBe(KdsToOpenEhrParityExceptions.Approved.Count(exception => exception.Patient == patient && exception.Family == KdsToOpenEhrParityExceptions.N2));
    }

    private static string[] DroppedVersionWarnings(int patient)
    {
        // Entry 3 (and 4 from patient 3) is a specimen; the analyte observations follow it.
        static string Specimen(string mapping, int entry, string fhirTail, string node) => Warning(mapping, entry, fhirTail, SpecimenCluster, node);
        static string Method(int entry) => Warning("testmethod", entry, "method", AnalyteCluster, "at0028");
        static string Warning(string mapping, int entry, string fhirTail, string cluster, string node) => $"{mapping}|Bundle.entry[{entry}].resource.{fhirTail}|{cluster}/items[{node}]";
        string[] BodySiteAndType(int entry) => [Specimen("specimenCollectionBodySite", entry, "collection.bodySite", "at0087"), Specimen("type", entry, "type", "at0029")];

        return patient switch
        {
            1 => [Specimen("specimenCollectionMethod", 3, "collection.method", "at0007"), .. BodySiteAndType(3), .. Enumerable.Range(4, 5).Select(Method)],
            2 => [.. BodySiteAndType(3), .. Enumerable.Range(4, 4).Select(Method)],
            _ => [.. BodySiteAndType(3), .. BodySiteAndType(4), .. Enumerable.Range(5, 3).Select(Method)],
        };
    }

    [Theory]
    [MemberData(nameof(Patients))]
    public void GivenAKdsInput_WhenMappingToOpenEhr_ThenTheResultIsUnmappedOnlyForTheDocumentedDiagnostics(int patient)
    {
        // Pin choice: the exact multiset of Unmapped contributors (category, code, mapping name, path), plus the closed set
        // of issue codes. Lossy and unmapped-source counts and every message text stay unpinned: they move with the mapping set.
        var result = Map(patient).Result;

        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.Select(issue => issue.Code).Distinct().ShouldBeSubsetOf(KnownCodes);
        result.Issues.Where(IsUnmappedContributor).Select(Describe).ShouldBe(patient == 1 ? UnmappedContributors : [.. UnmappedContributors, IssuedEventTimeConflict], ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(Patients))]
    public void GivenTheF125IdentifierIntoDvTextGap_WhenMappingToOpenEhr_ThenItIsAnIssueOnlyAndTheGoldenValueIsStillWritten(int patient)
    {
        // F125 (C-DT, Merlin): berichtIdParent's Identifier -> DV_TEXT is refused, but the child mapping writes
        // identifier.value to the same ELEMENT, so the composition differs from the golden nowhere there.
        var mapped = Map(patient);
        var issue = mapped.Result.Issues.Single(candidate => candidate.MappingName == "berichtIdParent");
        issue.Code.ShouldBe(FhirConnectIssueCodes.DataType);
        issue.DataTypeIssue.ShouldNotBeNull().Severity.ShouldBe(ConversionIssueSeverity.Fatal);

        var identity = mapped.Actual["context"]!["other_context"]!["items"]!.AsArray().Select((item, index) => (item, index)).Single(entry => entry.item!["archetype_node_id"]!.GetValue<string>() == "at0002");
        var pointer = "/context/other_context/items/" + identity.index;
        SemanticJson.Compare(mapped.Expected["context"]!["other_context"]!["items"]![identity.index], identity.item).ShouldBeEmpty();
        Differences(patient).ShouldNotContain(difference => difference.Pointer.StartsWith(pointer, StringComparison.Ordinal));
        KdsToOpenEhrParityExceptions.Approved.ShouldNotContain(exception => exception.Pointer.StartsWith(pointer, StringComparison.Ordinal));
    }

    private static string Golden(int patient) => $"{Goldens}Composition-mii-exa-test-data-patient-{patient}-labreport-1.json";

    private static IReadOnlyList<JsonDifference> Differences(int patient)
    {
        var mapped = Map(patient);
        mapped.Result.Value.ShouldNotBeNull(string.Join("\n", mapped.Result.Issues));
        return SemanticJson.Compare(mapped.Expected, mapped.Actual);
    }

    private static Mapped Map(int patient) => Mappings.GetOrAdd(patient, MapNew);

    private static Mapped MapNew(int patient)
    {
        var input = File.ReadAllBytes(RepoRoot.Combine($"{Inputs}DiagnosticReport-mii-exa-test-data-patient-{patient}-labreport-1.json"));
        var context = PlanFixture.Context() with { TemplateId = KdsTemplate.TemplateId };
        var result = new FhirConnectEngine(KdsRepository, null, [KdsTemplate], KdsSettings).ToOpenEhr(input, Abstractions.FhirVersion.R4, KdsTemplate.TemplateId, context);
        var expected = JsonNode.Parse(OpenEhrJson.Serialize(OpenEhrJson.Deserialize<Composition>(File.ReadAllText(RepoRoot.Combine(Golden(patient))))))!;
        var actual = result.Value is { } composition ? JsonNode.Parse(OpenEhrJson.Serialize(composition))! : JsonNode.Parse("{}")!;
        return new Mapped(result, expected, actual);
    }

    private static SourceBundle Source(int patient) =>
        new(JsonNode.Parse(File.ReadAllText(RepoRoot.Combine($"{Inputs}DiagnosticReport-mii-exa-test-data-patient-{patient}-labreport-1.json")))!);

    private static IEnumerable<JsonObject> Items(JsonNode composition) =>
        composition["content"]![0]!["data"]!["events"]![0]!["data"]!["items"]!.AsArray().Select(item => item!.AsObject());

    private static JsonObject Element(JsonObject cluster, string nodeId) =>
        cluster["items"]!.AsArray().Single(item => item!["archetype_node_id"]!.GetValue<string>() == nodeId)!.AsObject();

    private static bool IsUnmappedContributor(FhirConnectIssue issue) =>
        issue.Code is FhirConnectIssueCodes.UnsupportedConstruct or FhirConnectIssueCodes.UnresolvedPath or FhirConnectIssueCodes.OpenEhrConflict
            || issue.DataTypeIssue?.Severity == ConversionIssueSeverity.Fatal;

    private static string Describe(FhirConnectIssue issue) => $"{issue.Category}|{issue.Code}|{issue.MappingName}|{issue.OpenEhrPath}|{issue.DataTypeIssue?.Path}";

    private sealed record Mapped(FhirConnectResult<Composition> Result, JsonNode Expected, JsonNode Actual);

    /// <summary>The input Bundle, its resources by type and by <c>Type/id</c> reference.</summary>
    private sealed class SourceBundle(JsonNode bundle)
    {
        private readonly Dictionary<string, JsonObject> _byReference = bundle["entry"]!.AsArray()
            .Select(entry => entry!["resource"]!.AsObject())
            .ToDictionary(resource => resource["resourceType"]!.GetValue<string>() + "/" + resource["id"]!.GetValue<string>(), StringComparer.Ordinal);

        public ILookup<string, JsonObject> Resources => _byReference.Values.ToLookup(resource => resource["resourceType"]!.GetValue<string>(), StringComparer.Ordinal);

        public JsonObject Resolve(string reference) => _byReference[reference];
    }
}
