// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// A supplied entry is published inside the Bundle object, its entry array and the entry object, so it may open at most
/// 61 more JSON containers before <see cref="FhirJson"/> refuses the 65th. Deeper input is refused at the entry, as a
/// value-free issue, whatever duplicate names it holds; it never escapes the builder or breaks serialization.
/// </summary>
public class SuppliedDepthTests
{
    private const string TargetUrl = "urn:uuid:6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b";

    private static readonly JsonDocumentOptions Deep = new() { MaxDepth = 512 };

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnEntryAtTheBundleNestingLimit_WhenBuilding_ThenOnlyAContainerPastItIsRefused(bool oneLevelDeeper)
    {
        // 29 nested extensions put the innermost Extension object at level 64; a valueCoding below it opens the 65th.
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Patient(Nested(29, oneLevelDeeper ? """{"url":"urn:leaf","valueCoding":{"code":"c"}}""" : """{"url":"urn:leaf","valueString":"v"}""")), WriterSession.Origin);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"final"}""")!.AsObject(), WriterSession.Origin);

        var built = bundle.Build();

        var json = FhirJson.ToJson(built);
        built["entry"]!.AsArray().Count.ShouldBe(oneLevelDeeper ? 1 : 2);
        json.ShouldContain("\"status\":\"final\"");
        if (oneLevelDeeper)
        {
            var issue = _session.SingleIssue();
            (issue.Severity, issue.Code, issue.FhirPath, issue.Line, issue.Column)
                .ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirDepthLimit, "Bundle.entry.resource", 3, 5));
        }
        else
        {
            _session.Issues.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenADeepEntry_WhenAnotherEntryReferencesIt_ThenTheRefusalNeverEscapesAndTheReferenceIsPruned(bool duplicateBelowTheRoot)
    {
        const string Leaf = """{"url":"urn:leaf","valueString":"v"}""";
        var extension = duplicateBelowTheRoot ? """{"url":"urn:a","url":"urn:b","extension":[""" + Nested(40, Leaf) + "]}" : Nested(40, Leaf);
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Patient(extension, id: "p"), WriterSession.Origin, fullUrl: TargetUrl);
        bundle.AddEntry(JsonNode.Parse($$$"""{"resourceType":"Observation","status":"final","subject":{"reference":"{{{TargetUrl}}}"}}""")!.AsObject(), WriterSession.Origin);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"amended","subject":{"reference":"Patient/p"}}""")!.AsObject(), WriterSession.Origin);

        var built = bundle.Build();

        FhirJson.ToJson(built).ShouldBe("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final"}},{"resource":{"resourceType":"Observation","status":"amended"}}]}""");
        _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe([
            (FhirConnectIssueCodes.FhirDepthLimit, "Bundle.entry.resource"),
            (FhirConnectIssueCodes.UnresolvedReference, "Observation.subject.reference"),
            (FhirConnectIssueCodes.UnresolvedReference, "Observation.subject.reference"),
        ]);
        _session.Issues.ShouldAllBe(i => i.Line == 3 && !i.Message.Contains("urn:"));
    }

    [Fact]
    public void GivenADeepEntryWithDuplicateRootMembers_WhenAdding_ThenItsClaimsCannotBeReadAndTheBundleIsWithheld()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"final"}""")!.AsObject(), WriterSession.Origin);
        var text = """{"resourceType":"Patient","id":"a","id":"b","extension":[""" + Nested(40, """{"url":"urn:leaf","valueString":"v"}""") + "]}";

        bundle.AddEntry(JsonNode.Parse(text, documentOptions: Deep)!.AsObject(), WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        var withheld = _session.Issues.Where(i => i.Severity == FhirConnectIssueSeverity.Error).ShouldHaveSingleItem();
        (withheld.Code, withheld.FhirPath, withheld.Line).ShouldBe((FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry", 3));
    }

    [Fact]
    public void GivenAProgrammaticNodeThousandsOfLevelsDeep_WhenAdding_ThenTheCheckStopsAtTheLimit()
    {
        JsonObject leaf = new() { ["url"] = "urn:leaf", ["valueString"] = "v" };
        for (var i = 0; i < 5000; i++)
        {
            leaf = new JsonObject { ["url"] = "urn:x", ["extension"] = new JsonArray(leaf) };
        }

        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(new JsonObject { ["resourceType"] = "Patient", ["extension"] = new JsonArray(leaf) }, WriterSession.Origin);

        // Its claims would be read by writing it past the writer's own 1,000-level limit: they cannot be established.
        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.Select(i => i.Code).ShouldBe([FhirConnectIssueCodes.FhirDepthLimit, FhirConnectIssueCodes.ResourceWithheld]);
    }

    [Fact]
    public void GivenADeepEntryWithoutAResourceType_WhenAdding_ThenTheProgrammerErrorStillThrowsWithoutIssues()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var text = """{"active":true,"extension":[""" + Nested(40, """{"url":"urn:leaf","valueString":"v"}""") + "]}";

        Should.Throw<ArgumentException>(() => bundle.AddEntry(JsonNode.Parse(text, documentOptions: Deep)!.AsObject(), WriterSession.Origin));

        _session.Issues.ShouldBeEmpty();
    }

    private static JsonObject Patient(string extension, string? id = null)
    {
        var idMember = id is null ? string.Empty : $"\"id\":\"{id}\",";
        return JsonNode.Parse($$"""{"resourceType":"Patient",{{idMember}}"extension":[{{extension}}]}""", documentOptions: Deep)!.AsObject();
    }

    // levels Extension objects, each in its parent's extension array, around the innermost one.
    private static string Nested(int levels, string innermost)
    {
        var text = innermost;
        for (var i = 0; i < levels; i++)
        {
            text = "{\"url\":\"urn:x\",\"extension\":[" + text + "]}";
        }

        return text;
    }
}
