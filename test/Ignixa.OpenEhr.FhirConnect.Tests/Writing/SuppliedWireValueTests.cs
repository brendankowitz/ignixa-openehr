// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// A supplied JsonNode may hold CLR values (JsonValue.Create(Uri), a date or a number) rather than parsed JSON. They are
/// read in the wire form they are published in, so every check gives the same outcome as for the equivalent parsed text.
/// </summary>
public class SuppliedWireValueTests
{
    private const string TargetUrl = "urn:uuid:6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b";

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAReferenceToAnOmittedEntry_WhenItsTextIsAClrUri_ThenItIsPrunedLikeTheParsedText(bool clrUri)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        // Malformed primitive metadata disqualifies the member; its claims still retire references to it.
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Patient","id":"p","_id":{"id":7}}""")!.AsObject(), WriterSession.Origin, fullUrl: TargetUrl);
        var observation = JsonNode.Parse("""{"resourceType":"Observation","status":"final","subject":{"display":"sample"},"focus":[{"display":"kept"}]}""")!.AsObject();
        observation["subject"]!["reference"] = clrUri ? JsonValue.Create(new Uri(TargetUrl)) : TargetUrl;
        observation["focus"]![0]!["reference"] = clrUri ? JsonValue.Create(new Uri("https://example.org/fhir/Patient/live")) : "https://example.org/fhir/Patient/live";
        bundle.AddEntry(observation, WriterSession.Origin);

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final",
              "focus":[{"display":"kept","reference":"https://example.org/fhir/Patient/live"}]}}]}
            """);
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenALocalReferenceWithoutATarget_WhenItsTextIsAClrUri_ThenItIsPrunedLikeTheParsedText(bool clrUri)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var observation = JsonNode.Parse("""{"resourceType":"Observation","status":"final","subject":{"display":"sample"}}""")!.AsObject();
        observation["subject"]!["reference"] = clrUri ? JsonValue.Create(new Uri("#absent", UriKind.Relative)) : "#absent";
        bundle.AddEntry(observation, WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final"}}]}""");
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.UnresolvedReference);
    }

    [Fact]
    public void GivenClrValuesOtherThanStrings_WhenBuilding_ThenTheyArePublishedInTheirWireForm()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var observation = new JsonObject
        {
            ["resourceType"] = "Observation",
            ["status"] = "final",
            ["issued"] = JsonValue.Create(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero)),
            ["valueQuantity"] = new JsonObject { ["value"] = JsonValue.Create(1.5m), ["system"] = JsonValue.Create(new Uri("http://unitsofmeasure.org")) },
        };
        bundle.AddEntry(observation, WriterSession.Origin);

        var built = bundle.Build();

        var resource = built["entry"]![0]!["resource"]!;
        resource["issued"]!.AsValue().TryGetValue<string>(out var issued).ShouldBeTrue();
        issued.ShouldBe("2024-01-02T03:04:05+00:00");
        resource["valueQuantity"]!["system"]!.AsValue().TryGetValue<string>(out var system).ShouldBeTrue();
        system.ShouldBe("http://unitsofmeasure.org");
        resource["valueQuantity"]!["value"]!.GetValueKind().ShouldBe(System.Text.Json.JsonValueKind.Number);
        FhirJson.ToJson(built).ShouldContain("\"value\":1.5");
        _session.Issues.ShouldBeEmpty();
    }
}
