// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Supplied text that is not well-formed UTF-16 (an escaped or CLR lone surrogate) and CLR numbers JSON cannot represent
/// have no faithful wire form. Such an entry is refused with a value-free issue; nothing escapes the builder.
/// </summary>
public class SuppliedUnreadableValueTests
{
    private const string TargetUrl = "urn:uuid:6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b";

    private readonly WriterSession _session = new();

    public static TheoryData<string> Entries => new()
    {
        "escaped-surrogate",
        "escaped-surrogate-in-narrative",
        "escaped-surrogate-below-duplicate",
        "escaped-surrogate-property-name",
        "clr-lone-surrogate",
        "clr-surrogate-char",
        "clr-nan",
        "clr-structured-label",
        "clr-structured",
        "clr-infinite-float",
    };

    [Theory]
    [MemberData(nameof(Entries))]
    public void GivenAValueWithoutAFaithfulWireForm_WhenBuilding_ThenOnlyThatEntryIsRefusedAndItsIdentityIsRetired(string input)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Entry(input), WriterSession.Origin, fullUrl: TargetUrl);
        bundle.AddEntry(JsonNode.Parse($$$"""{"resourceType":"Observation","status":"final","subject":{"reference":"{{{TargetUrl}}}"}}""")!.AsObject(), WriterSession.Origin);

        var built = bundle.Build();

        // Parsed text that cannot be transcoded also stops the bounded write that would establish the entry's claims
        // without expanding its root, so the Bundle is withheld. A CLR value can only sit in objects already expanded,
        // so the claims of such an entry are read and retire references to it.
        if (input.StartsWith("escaped", StringComparison.Ordinal))
        {
            FhirJson.ToJson(built).ShouldBe("""{"resourceType":"Bundle","type":"collection"}""");
            _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe([
                (FhirConnectIssueCodes.FhirSchema, "Bundle.entry.resource"),
                (FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry"),
            ]);
        }
        else
        {
            FhirJson.ToJson(built).ShouldBe("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final"}}]}""");
            _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe([
                (FhirConnectIssueCodes.FhirSchema, "Bundle.entry.resource"),
                (FhirConnectIssueCodes.UnresolvedReference, "Observation.subject.reference"),
            ]);
        }
        _session.Issues.ShouldAllBe(i => i.Line == 3 && !i.Message.Contains("sample"));
    }

    [Fact]
    public void GivenAMalformedPropertyNameAtTheRoot_WhenAdding_ThenItsClaimsCannotBeReadAndTheBundleIsWithheld()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"final"}""")!.AsObject(), WriterSession.Origin);

        bundle.AddEntry(JsonNode.Parse("{\"resourceType\":\"Patient\",\"id\":\"p\",\"\\uD800\":1}")!.AsObject(), WriterSession.Origin, fullUrl: TargetUrl);

        FhirJson.ToJson(bundle.Build()).ShouldBe("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.Select(i => (i.Severity, i.Code, i.FhirPath)).ShouldBe([
            (FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirSchema, "Bundle.entry.resource"),
            (FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry"),
        ]);
    }

    private static JsonObject Entry(string input)
    {
        const string Text = "{\"resourceType\":\"Patient\",\"id\":\"p\",\"name\":[{\"text\":\"sample\\uD800\"}]}";
        switch (input)
        {
            case "escaped-surrogate":
                return JsonNode.Parse(Text)!.AsObject();
            case "escaped-surrogate-in-narrative":
                return JsonNode.Parse("{\"resourceType\":\"Patient\",\"id\":\"p\",\"text\":{\"status\":\"generated\",\"div\":\"<div>sample\\uDC00</div>\"}}")!.AsObject();
            case "escaped-surrogate-property-name":
                return JsonNode.Parse("{\"resourceType\":\"Patient\",\"id\":\"p\",\"name\":[{\"text\":\"sample\",\"\\uD800\":1}]}")!.AsObject();
            case "escaped-surrogate-below-duplicate":
                return JsonNode.Parse("{\"resourceType\":\"Patient\",\"id\":\"p\",\"name\":[{\"text\":\"a\",\"text\":\"sample\\uD800\"}]}")!.AsObject();
        }

        var patient = new JsonObject { ["resourceType"] = "Patient", ["id"] = "p" };
        switch (input)
        {
            case "clr-lone-surrogate":
                patient["name"] = new JsonArray(new JsonObject { ["text"] = JsonValue.Create("sample\uD800") });
                break;
            case "clr-surrogate-char":
                patient["name"] = new JsonArray(new JsonObject { ["text"] = JsonValue.Create('\uDC00') });
                break;
            case "clr-structured-label":
                // Serialized, the CLR string writes its lone surrogate as U+FFFD: a different label than the caller's.
                patient["meta"] = new JsonObject { ["security"] = new JsonArray(JsonValue.Create(new { system = "urn:labels", code = "R\uD800" })) };
                break;
            case "clr-structured":
                patient["name"] = new JsonArray(JsonValue.Create(new { text = "sample" }));
                break;
            case "clr-nan":
                patient["multipleBirthInteger"] = JsonValue.Create(double.NaN);
                break;
            default:
                patient["multipleBirthInteger"] = JsonValue.Create(float.PositiveInfinity);
                break;
        }

        return patient;
    }
}
