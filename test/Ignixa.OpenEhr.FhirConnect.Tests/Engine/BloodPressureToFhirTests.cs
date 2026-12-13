// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// AC5 blood pressure: the canonical derivative of openFHIR's blood-pressure_flat.json, mapped with the ported
/// blood_pressure set, satisfies every assertion of openFHIR's BloodPressureToFhirTest.assertBloodPressureFhir
/// (core/src/test/java/com/syntaric/openfhir/mapping/bloodpressure/BloodPressureToFhirTest.java at 554a83b5).
/// </summary>
/// <remarks>
/// <para>
/// Exclusions: none. The port removed the <c>feederAudit</c> mappings (they use <c>mappingCode</c>), but no assertion
/// of BloodPressureToFhirTest reads feederAudit or anything only a programmed mapping produces, so every assertion is
/// replicated below.
/// </para>
/// <para>
/// Approved representation difference (coordinator ruling): openFHIR asserts the six quantity values with
/// <c>BigDecimal.toPlainString()</c> as "501.0" etc. (BloodPressureToFhirTest.java:105-141 at 554a83b5). That ".0" comes
/// from Java printing a double, not from the source: the derivative declares no DV_QUANTITY.precision. The values are
/// asserted exactly equal; when DV_QUANTITY.precision is absent the engine places no requirement on the decimal scale,
/// and the data-type converter writes 501.
/// </para>
/// </remarks>
public class BloodPressureToFhirTests
{
    [Fact]
    public void GivenTheBloodPressureCanonicalDerivative_WhenValidatingAgainstItsTemplate_ThenItHasNoIssue()
    {
        var issues = TemplateValidator.Validate(Composition(BloodPressureComposition), Template(BloodPressureOpt));

        issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheBloodPressureComposition_WhenMappingToFhir_ThenTheBundleHoldsThreeObservationsFoundByTheirCodeText()
    {
        var bundle = Map();

        var resources = Resources(bundle);
        resources.Count.ShouldBe(3);
        resources.ShouldAllBe(resource => (string?)resource["resourceType"] == "Observation");
        Observation(bundle, "First bp").ShouldNotBeNull();
        Observation(bundle, "Second bp").ShouldNotBeNull();
        Observation(bundle, "Third bp").ShouldNotBeNull();
    }

    [Theory]
    [InlineData("First bp")]
    [InlineData("Second bp")]
    [InlineData("Third bp")]
    public void GivenTheBloodPressureComposition_WhenMappingToFhir_ThenEachBodySiteHasTheManualTextAndTheLocalCoding(string codeText)
    {
        var observation = Observation(Map(), codeText).ShouldNotBeNull();

        Text(observation, "bodySite", "text").ShouldBe("THIS IS LOCATION OF MEASUREMENT");
        Text(observation, "bodySite", "coding", "code").ShouldBe("at0025");
        Text(observation, "bodySite", "coding", "system").ShouldBe("local");
    }

    [Fact]
    public void GivenTheBloodPressureComposition_WhenMappingToFhir_ThenObservationsWithAClinicalInterpretationHaveThreeComponentsAndTheSecondHasTwo()
    {
        var bundle = Map();

        Items(Observation(bundle, "First bp"), "component").Count.ShouldBe(3);
        Items(Observation(bundle, "Third bp"), "component").Count.ShouldBe(3);
        Items(Observation(bundle, "Second bp"), "component").Count.ShouldBe(2);
    }

    [Fact]
    public void GivenTheBloodPressureComposition_WhenMappingToFhir_ThenEveryComponentIsCodedOnceWithSystolicOrDiastolicLoincOrIsTheInterpretation()
    {
        var bundle = Map();

        Items(Observation(bundle, "Second bp"), "component").ShouldAllBe(component => IsCodedOnce(component));
        foreach (var codeText in new[] { "First bp", "Third bp" })
        {
            Items(Observation(bundle, codeText), "component").ShouldAllBe(component => Text(component, "interpretation", "text") != null || IsCodedOnce(component));
        }
    }

    [Theory]
    [InlineData("First bp", "This is interpreted as 0th clin interpretation")]
    [InlineData("Third bp", "This is interpreted as 2th clin interpretation")]
    public void GivenTheBloodPressureComposition_WhenMappingToFhir_ThenTheClinicalInterpretationIsAComponentInterpretationText(string codeText, string interpretation)
    {
        Items(Observation(Map(), codeText), "component").ShouldContain(component => Text(component, "interpretation", "text") == interpretation);
    }

    [Theory]
    [InlineData("First bp", "8462-4", "501.0")]
    [InlineData("First bp", "8480-6", "500.0")]
    [InlineData("Second bp", "8462-4", "502.0")]
    [InlineData("Second bp", "8480-6", "600.0")]
    [InlineData("Third bp", "8462-4", "503.0")]
    [InlineData("Third bp", "8480-6", "700.0")]
    public void GivenTheBloodPressureComposition_WhenMappingToFhir_ThenTheComponentOfEachLoincCodeHasItsQuantityValue(string codeText, string loinc, string value)
    {
        var component = Items(Observation(Map(), codeText), "component").First(component => Text(component, "code", "coding", "code") == loinc);

        // Exact value, not scale: openFHIR's "501.0" (BloodPressureToFhirTest.java:105-141) is Java printing a double;
        // with no DV_QUANTITY.precision in the source the engine places no requirement on the decimal scale (see
        // GivenTheBloodPressureComposition_WhenReadingItsQuantities_ThenNoneDeclaresAPrecision).
        decimal.Parse(component["valueQuantity"]!["value"]!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBe(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The premise of the approved scale difference: no DV_QUANTITY of the derivative declares a precision. If one ever
    /// does, this fails, and the decimal scale of Quantity.value must then be asserted (honouring precision is the
    /// data-type converter's job).
    /// </summary>
    [Fact]
    public void GivenTheBloodPressureComposition_WhenReadingItsQuantities_ThenNoneDeclaresAPrecision()
    {
        var quantities = Descendants(JsonNode.Parse(File.ReadAllText(RepoRoot.Combine(BloodPressureComposition))))
            .OfType<JsonObject>()
            .Where(node => (string?)node["_type"] == "DV_QUANTITY")
            .ToList();

        quantities.Count.ShouldBeGreaterThanOrEqualTo(6);
        quantities.ShouldAllBe(quantity => !quantity.ContainsKey("precision"));
    }

    [Fact]
    public void GivenTheBloodPressureComposition_WhenMappingToFhir_ThenEveryObservationHasTheHardcodedPerformerDisplay()
    {
        Resources(Map()).ShouldAllBe(observation => Text(observation, "performer", "display") == "John Doe");
    }

    [Fact]
    public void GivenTheBloodPressureComposition_WhenMappingToFhir_ThenTheBundleSerializesThroughIgnixaAndReparsesUnchanged()
    {
        var bundle = Map();

        var json = FhirJson.ToJson(bundle);

        JsonNode.DeepEquals(JsonNode.Parse(json), bundle).ShouldBeTrue();
    }

    private static bool IsCodedOnce(JsonObject component) =>
        Items(component["code"], "coding") is [var coding] && (string?)coding["code"] is "8480-6" or "8462-4";

    private static IEnumerable<JsonNode> Descendants(JsonNode? node)
    {
        if (node is null)
        {
            yield break;
        }

        yield return node;
        IEnumerable<JsonNode?> children = node switch
        {
            JsonObject obj => obj.Select(pair => pair.Value),
            JsonArray array => array,
            _ => [],
        };
        foreach (var descendant in children.SelectMany(Descendants))
        {
            yield return descendant;
        }
    }

    private static JsonObject? Observation(JsonObject bundle, string codeText) =>
        Resources(bundle).FirstOrDefault(resource => Text(resource, "code", "text") == codeText);

    private static JsonObject Map()
    {
        var result = new FhirConnectEngine(BloodPressureRepository).ToFhir(Composition(BloodPressureComposition), "Blood Pressure", new ToFhirContext());
        return result.Value.ShouldNotBeNull(string.Join("\n", result.Issues));
    }
}
