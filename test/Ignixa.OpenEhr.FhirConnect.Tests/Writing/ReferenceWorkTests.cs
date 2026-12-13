// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class ReferenceWorkTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("Patient/p")]
    [InlineData("#missing")]
    public void GivenRepeatedReferences_WhenPruned_ThenArrayWorkIsLinearAndOnePositionReportsTheCount(string missing)
    {
        var graph = new BundleReferenceIntegrity(_session.Issues);
        var patient = graph.Register("Patient", "p", null);
        MemberAdmission.AdmitMember(BadPatient(), WriterSession.Origin, _session.Issues, patient).ShouldBeFalse();
        var observation = graph.Register("Observation", null, null);
        var resource = Observation();
        var focus = resource["focus"]!.AsArray();
        focus.Add(Reference("Patient/first"));
        for (var i = 0; i < 128; i++)
        {
            focus.Add(Reference(missing));
        }

        focus.Add(Reference("Patient/last"));
        MemberAdmission.AdmitMember(resource, WriterSession.Origin, _session.Issues, observation,
            () => LocalReferenceIntegrity.CheckSupplied(resource, "Observation", WriterSession.Origin, _session.Issues, observation)).ShouldBeTrue();
        graph.Prune();

        observation.Resource!["focus"].ShouldBeJson("""[{"reference":"Patient/first"},{"reference":"Patient/last"}]""");
        graph.ArraySlotsVisited.ShouldBe(130); // One visit per original slot, not one suffix shift per omission.
        _session.Issues.Count.ShouldBe(2); // One identity warning, one array warning.
        var issue = _session.Issues[1];
        (issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column).ShouldBe(
            (FhirConnectIssueCodes.UnresolvedReference, "Observation.focus.reference", "test.yml", 3, 5));
        issue.Message.ShouldContain("128");
        issue.Message.ShouldNotContain(missing);
    }

    [Theory]
    [InlineData("Patient/live")]
    [InlineData("#missing")]
    public void GivenOneReferenceCreditLeft_WhenCollectingInANestedNamespace_ThenItCannotKeepAPartialIndex(string text)
    {
        var graph = new BundleReferenceIntegrity(_session.Issues);
        var source = graph.Register("Observation", null, null);
        var reference = Reference("Patient/live");
        for (var i = 0; i < 99_999; i++)
        {
            source.Record(reference, "Patient/live", WriterSession.Origin);
        }

        var observation = Observation();
        observation["focus"]!.AsArray().Add(Reference(text));
        observation["focus"]!.AsArray().Add(Reference(text));
        var nested = new JsonObject
        {
            ["resourceType"] = "Bundle", ["type"] = "collection",
            ["entry"] = new JsonArray(new JsonObject { ["resource"] = observation }),
        };
        var keep = LocalReferenceIntegrity.CheckSupplied(nested, "Bundle", WriterSession.Origin, _session.Issues,
            graph.Register("Bundle", null, null));

        keep.ShouldBeFalse();
        graph.CanPublish.ShouldBeFalse();
        CheckWithheld(_session.SingleIssue(), "Reference.reference");
        observation["focus"]!.AsArray().Count.ShouldBe(2);
    }

    [Fact]
    public void GivenCollectionFitsButRemovalDoesNot_WhenBuilding_ThenNoReadyEntryIsPublished()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(BadPatient(), WriterSession.Origin);
        var resource = Observation();
        var focus = resource["focus"]!.AsArray();
        for (var i = 0; i < 49_999; i++)
        {
            focus.Add(Reference("Patient/live"));
        }

        // Only one actual drop, at the end. Indexing and resolving fit exactly; its removal does not.
        focus.Add(Reference("Patient/p"));
        bundle.AddEntry(resource, WriterSession.Origin);
        var built = bundle.Build();

        built.ContainsKey("entry").ShouldBeFalse();
        _session.Issues.Count.ShouldBe(2);
        CheckWithheld(_session.Issues[1], "Observation.focus.reference");
    }

    private static void CheckWithheld(FhirConnectIssue issue, string path)
    {
        (issue.Code, issue.Severity, issue.File, issue.Line, issue.Column).ShouldBe(
            (FhirConnectIssueCodes.ResourceWithheld, FhirConnectIssueSeverity.Error, "test.yml", 3, 5));
        issue.FhirPath.ShouldBe(path);
        issue.Message.ShouldNotContain("Patient/");
    }

    private static JsonObject Observation() => new() { ["resourceType"] = "Observation", ["focus"] = new JsonArray() };

    private static JsonObject Reference(string text) => new() { ["reference"] = text };

    private static JsonObject BadPatient() =>
        JsonNode.Parse("""{"resourceType":"Patient","id":"p","meta":{"versionId":"bad id"}}""")!.AsObject();
}
