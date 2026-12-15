// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// An entry refused before projection still retires its identity. Its root claims are read in the same wire form the
/// projection admits, so a CLR-backed id names the same target as the parsed text; claims that cannot be read at all
/// withhold the Bundle rather than leave a Reference to the omitted entry.
/// </summary>
public class RefusedEntryClaimTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("char")]
    [InlineData("uri")]
    [InlineData("string")]
    public void GivenARefusedEntryWithAClrBackedId_WhenAnotherEntryReferencesIt_ThenTheReferenceIsPruned(string kind)
    {
        var patient = new JsonObject
        {
            ["resourceType"] = "Patient",
            ["id"] = kind switch { "char" => JsonValue.Create('p'), "uri" => JsonValue.Create(new Uri("p", UriKind.Relative)), _ => JsonValue.Create("p") },
            ["multipleBirthInteger"] = JsonValue.Create(double.NaN),
        };
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(patient, WriterSession.Origin);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}""")!.AsObject(), WriterSession.Origin);

        FhirJson.ToJson(bundle.Build()).ShouldBe("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final"}}]}""");
        _session.Issues.Select(i => i.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.UnresolvedReference]);
    }

    [Fact]
    public void GivenARefusedEntryWhoseIdHasNoWireForm_WhenAdding_ThenTheBundleIsWithheld()
    {
        var patient = new JsonObject { ["resourceType"] = "Patient", ["id"] = JsonValue.Create('\uD800') };
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}""")!.AsObject(), WriterSession.Origin);

        bundle.AddEntry(patient, WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.Severity == FhirConnectIssueSeverity.Error);
    }
}
