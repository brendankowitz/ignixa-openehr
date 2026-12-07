// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// AC5 lab case: the 11 pairs of openFHIR's LaborberichtToFHIRTest (core/src/test/java/com/syntaric/openfhir/mapping/kds/
/// laborbericht/LaborberichtToFHIRTest.java:27-54 and 73-85 at 554a83b5), mapped with the ported KDS Laborbericht set and
/// compared strictly with the goldens. The only tolerated differences are the lists in <see cref="KdsParityExceptions"/>.
/// </summary>
public class KdsLaborberichtParityTests
{
    private const string Compositions = "vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/output/";
    private const string Goldens = "vendor/openfhir-fixtures/kds/laborbericht/toFHIR/output/";

    /// <summary>The fixtures write a CODE_PHRASE version as <c>system (version)</c>, for example <c>http://snomed.info/sct (20230731)</c>.</summary>
    private static readonly ToFhirContext Context = new()
    {
        ConversionOptions = ConversionOptions.Default with { TerminologyIdVersionFormat = TerminologyIdVersionFormat.Parenthetical },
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
        var untolerated = Differences(composition, golden).Where(difference => !KdsParityExceptions.All.Any(exception => exception.Matches(golden, difference))).ToList();

        untolerated.ShouldBeEmpty($"{untolerated.Count} difference(s) from {golden}:\n" + string.Join("\n", untolerated));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void GivenTheParityExceptionsOfAPair_WhenMappingToFhir_ThenEachStillOccurs(string composition, string golden)
    {
        var differences = Differences(composition, golden);

        var stale = KdsParityExceptions.All.Where(exception => exception.File == golden && !differences.Any(difference => exception.Matches(golden, difference))).ToList();

        stale.ShouldBeEmpty("stale exceptions:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void GivenTheParityExceptionLists_WhenListingTheirFiles_ThenEachNamesOneOfThePairs()
    {
        var goldens = Pairs().Select(pair => (string)pair[1]).ToHashSet();

        KdsParityExceptions.All.ShouldAllBe(exception => goldens.Contains(exception.File));
    }

    private static IReadOnlyList<JsonDifference> Differences(string composition, string golden)
    {
        var result = new FhirConnectEngine(KdsRepository).ToFhir(Composition(Compositions + composition), "KDS_Laborbericht", Context);
        var bundle = result.Value.ShouldNotBeNull(string.Join("\n", result.Issues));
        return SemanticJson.Compare(SemanticJson.ParseGolden(File.ReadAllText(RepoRoot.Combine(Goldens + golden))), bundle);
    }
}
