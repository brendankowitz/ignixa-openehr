// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Shared labels, settings and ingress runners for the security-label tests.</summary>
internal static class SecurityLabelHarness
{
    public const string HtestJson = """{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"HTEST"}""";
    public const string ConfidentialityRJson = """{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}""";

    /// <summary>The settings of the allow-list that carries <c>v3-ActReason|HTEST</c> only.</summary>
    public static ToOpenEhrSettings HtestSettings => new() { CarriedSecurityLabels = new HashSet<SecurityLabel> { EngineFixtures.HtestLabel } };

    /// <summary>A <c>meta.security</c> member (with its trailing comma) holding <paramref name="labels"/>.</summary>
    public static string Meta(params string[] labels) => "\"meta\":{\"security\":[" + string.Join(",", labels) + "]},";

    /// <summary>An engine over the inbound test template that reads <paramref name="resource"/> with <paramref name="mappings"/>.</summary>
    public static FhirConnectEngine Build(string resource, string mappings, ToOpenEhrSettings settings, IDataTypeConverter? converter = null, string? preprocessor = null)
    {
        var repository = resource == "Observation"
            ? ToOpenEhrWalkTests.Repository(mappings)
            : EngineHarness.Load(
                EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, resource, mappings, preprocessor),
                EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));
        return new FhirConnectEngine(repository, converter, [InboundTemplate.Template], settings);
    }

    /// <summary>Converts <paramref name="json"/> through the chosen ingress.</summary>
    public static FhirConnectResult<Composition> Convert(FhirConnectEngine engine, string json, SourceIngress ingress)
    {
        var context = InboundHarness.Context(InboundTemplate.TemplateId);
        switch (ingress)
        {
            case SourceIngress.Node:
                return engine.ToOpenEhr(InboundHarness.Node(json), InboundTemplate.TemplateId, context);
            case SourceIngress.Utf8:
                return engine.ToOpenEhr(Encoding.UTF8.GetBytes(json), FhirVersion.R4, InboundTemplate.TemplateId, context);
            default:
                using (var document = JsonDocument.Parse(json))
                {
                    return engine.ToOpenEhr(document.RootElement, FhirVersion.R4, InboundTemplate.TemplateId, context);
                }
        }
    }

    /// <summary>A minimal Observation with <paramref name="labels"/>, whose text marks it as private.</summary>
    public static string Observation(string id, params string[] labels) =>
        "{\"resourceType\":\"Observation\",\"id\":\"" + id + "\"," + Meta(labels) + "\"status\":\"final\",\"code\":{\"text\":\"SECRET-" + id + "\"}}";

    /// <summary>A collection Bundle whose own label is allowed (HTEST), holding <paramref name="resources"/> as entries.</summary>
    public static string AllowedBundle(params string[] resources) =>
        "{\"resourceType\":\"Bundle\",\"type\":\"collection\"," + Meta(HtestJson) + "\"entry\":[" + string.Join(",", resources.Select(resource => "{\"resource\":" + resource + "}")) + "]}";

    /// <summary>Asserts that the Note is empty and exactly one value-free <c>resource-withheld</c> is reported at <paramref name="path"/>.</summary>
    public static void ShouldWriteNothingAndWithhold(FhirConnectResult<Composition> result, string path)
    {
        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem(InboundHarness.Describe(result)).FhirPath.ShouldBe(path);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
        InboundHarness.ShouldNotDisclose(result, "Confidentiality");
        InboundHarness.ShouldNotDisclose(result, "ActReason");
    }

    /// <summary>Asserts that the Note holds exactly <paramref name="text"/> and nothing is withheld.</summary>
    public static void ShouldWrite(FhirConnectResult<Composition> result, string text)
    {
        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Note).ShouldBe([text], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld, InboundHarness.Describe(result));
    }
}