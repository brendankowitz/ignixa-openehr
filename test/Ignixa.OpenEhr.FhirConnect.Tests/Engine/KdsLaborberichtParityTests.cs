// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// AC5 lab case: the 11 pairs of openFHIR's LaborberichtToFHIRTest (core/src/test/java/com/syntaric/openfhir/mapping/kds/
/// laborbericht/LaborberichtToFHIRTest.java:27-54 and 73-85 at 554a83b5), mapped with the ported KDS Laborbericht set and
/// compared strictly with the goldens except for <see cref="KdsParityExceptions.Approved"/>.
/// </summary>
public class KdsLaborberichtParityTests
{
    private const string Compositions = "vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/output/";
    private const string Goldens = "vendor/openfhir-fixtures/kds/laborbericht/toFHIR/output/";

    /// <summary>Match openFHIR's display and unit choices and the fixtures' <c>system (version)</c> notation.</summary>
    private static readonly ToFhirContext OpenFhirContext = new()
    {
        ConversionOptions = ConversionOptions.Default with
        {
            TerminologyIdVersionFormat = TerminologyIdVersionFormat.Parenthetical,
            CodingDisplay = CodingDisplayPolicy.FallbackToValue,
            QuantityUnit = QuantityUnitPolicy.FallbackToUnits,
        },
    };

    public static TheoryData<string, string> Pairs()
    {
        var pairs = new TheoryData<string, string>();
        for (var patient = 1; patient <= 10; patient++)
        {
            pairs.Add($"Composition-mii-exa-test-data-patient-{patient}-labreport-1.json", $"DiagnosticReport-mii-exa-test-data-patient-{patient}-labreport-1.json");
        }

        pairs.Add("Composition_Laborbericht_bundle.json", "KDS_Laborbericht_bundle.json");
        return pairs;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void GivenAKdsLaborberichtComposition_WhenMappingToFhir_ThenTheBundleEqualsTheOpenFhirGoldenExceptForTheListedDifferences(string composition, string golden)
    {
        var untolerated = Differences(composition, golden).Where(difference => !KdsParityExceptions.Approved.Any(exception => exception.Matches(golden, difference))).ToList();

        untolerated.ShouldBeEmpty($"{untolerated.Count} difference(s) from {golden}:\n" + string.Join("\n", untolerated));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void GivenAKdsStatus_WhenMappingToFhir_ThenItMatchesTheGoldenWithoutExceptionAndBothLossesAreReported(string composition, string golden)
    {
        var result = Map(composition, OpenFhirContext);
        var report = Resources(result.Value.ShouldNotBeNull()).ShouldHaveSingleItem();
        var expectedStatus = ReadGolden(golden)["entry"]![0]!["resource"]!["status"]!.GetValue<string>();

        Text(report, "resourceType").ShouldBe("DiagnosticReport");
        Text(report, "status").ShouldBe(expectedStatus);
        var statusIssues = result.Issues.Where(issue => issue.FhirPath == "DiagnosticReport.status").ToList();
        statusIssues.Select(issue => issue.DataTypeIssue?.Path).ShouldBe(["DV_CODED_TEXT.defining_code.terminology_id", "DV_CODED_TEXT.value"]);
        statusIssues.ShouldAllBe(issue => issue.MappingName == "status" && issue.Code == FhirConnectIssueCodes.DataType
            && issue.Severity == FhirConnectIssueSeverity.Warning && issue.DataTypeIssue!.Severity == ConversionIssueSeverity.Warning);
        // Only the aggregate fixture contains the two unrepresentable offsetless timestamps.
        result.Fidelity.ShouldBe(golden == "KDS_Laborbericht_bundle.json" ? Fidelity.Unmapped : Fidelity.Lossy);
        KdsParityExceptions.Approved.ShouldNotContain(exception => exception.File == golden && exception.Pointer == "/entry/0/resource/status");
    }

    [Fact]
    public void GivenTheFirstKdsPatient_WhenUsingEngineDefaults_ThenTextAndCodedUnitsAreKeptWithoutDisplayFallbacks()
    {
        var result = Map("Composition-mii-exa-test-data-patient-1-labreport-1.json", new ToFhirContext());

        var report = Resources(result.Value.ShouldNotBeNull()).ShouldHaveSingleItem();
        var concept = report["code"].ShouldNotBeNull().AsObject();
        Text(concept, "text").ShouldBe("Laboratory report");
        Items(concept, "coding").ShouldHaveSingleItem().ContainsKey("display").ShouldBeFalse();

        var analyte = Items(report, "contained").Single(resource => Text(resource, "code", "coding", "code") == "26464-8");
        var quantity = analyte["valueQuantity"].ShouldNotBeNull().AsObject();
        Text(quantity, "code").ShouldBe("/nL");
        quantity.ContainsKey("unit").ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void GivenTheParityExceptionsOfAPair_WhenMappingToFhir_ThenEachStillOccurs(string composition, string golden)
    {
        var differences = Differences(composition, golden);

        var stale = KdsParityExceptions.Approved.Where(exception => exception.File == golden && !differences.Any(difference => exception.Matches(golden, difference))).ToList();

        stale.ShouldBeEmpty("stale exceptions:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void GivenTheApprovedKdsExceptions_WhenListed_ThenOnlyTheTwoOffsetlessGoldenTimestampsAreApproved()
    {
        const string Golden = "KDS_Laborbericht_bundle.json";
        const string Timestamp = "\"2022-02-03T05:05:06\"";
        const string Reason = "golden is invalid FHIR R4: dateTime/instant with time requires an offset";

        KdsParityExceptions.Approved.OrderBy(exception => exception.Pointer, StringComparer.Ordinal).ShouldBe(
        [
            new ParityException(Golden, "/entry/0/resource/contained/1/receivedTime", Timestamp, null, Reason),
            new ParityException(Golden, "/entry/0/resource/contained/2/issued", Timestamp, null, Reason),
        ]);
    }

    [Fact]
    public void GivenTheApprovedExceptions_WhenListingTheirFiles_ThenEachNamesOneOfThePairs()
    {
        var goldens = Pairs().Select(pair => (string)pair[1]).ToHashSet();

        KdsParityExceptions.Approved.ShouldAllBe(exception => goldens.Contains(exception.File));
    }

    private static IReadOnlyList<JsonDifference> Differences(string composition, string golden)
    {
        var result = Map(composition, OpenFhirContext);
        var bundle = result.Value.ShouldNotBeNull(string.Join("\n", result.Issues));
        return SemanticJson.Compare(ReadGolden(golden), bundle);
    }

    private static FhirConnectResult<JsonObject> Map(string composition, ToFhirContext context) =>
        new FhirConnectEngine(KdsRepository).ToFhir(Composition(Compositions + composition), "KDS_Laborbericht", context);

    private static JsonNode ReadGolden(string golden) => SemanticJson.ParseGolden(File.ReadAllText(RepoRoot.Combine(Goldens + golden)));
}
