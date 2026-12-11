// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class SuppliedKeyTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void GivenADuplicateKnownName_WhenAValueProjectsEmpty_ThenTheMemberIsStillRejected(bool firstEmpty, bool secondEmpty)
    {
        const string Empty = """{"foo":1}""";
        const string Known = """{"extension":[{"url":"urn:test:marker","valueBoolean":true}]}""";
        var candidate = JsonNode.Parse($$"""
            {"resourceType":"Patient","id":"p","_id":{{(firstEmpty ? Empty : Known)}},"_id":{{(secondEmpty ? Empty : Known)}}}
            """)!;
        var inner = new JsonObject
        {
            ["resourceType"] = "Bundle", ["type"] = "collection",
            ["entry"] = new JsonArray(new JsonObject { ["resource"] = candidate },
                new JsonObject { ["resource"] = new JsonObject { ["resourceType"] = "Patient", ["id"] = "q" } }),
        };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(inner, WriterSession.Origin);

        var members = builder.Build()["entry"]![0]!["resource"]!["entry"]!.AsArray();
        ((string?)members.ShouldHaveSingleItem()!["resource"]!["id"]).ShouldBe("q");
        session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.FhirSchema && i.FhirPath == "Bundle.entry");
    }

    [Theory]
    [InlineData("""{"resourceType":"Observation","status":"final","privateKey":{"reference":"Patient/w"}}""", """{"resourceType":"Observation","status":"final"}""", "Observation", 1)]
    [InlineData("""{"resourceType":"Patient","id":"p","privateKey":null,"private2":[17],"private3":"sample"}""", """{"resourceType":"Patient","id":"p"}""", "Patient", 3)]
    [InlineData("""{"resourceType":"Bundle","type":"collection","contained":[{"resourceType":"Patient","id":"w"}],"extension":[{"valueReference":{"reference":"Patient/w"}}]}""", """{"resourceType":"Bundle","type":"collection"}""", "Bundle", 2)]
    [InlineData("""{"resourceType":"Parameters","contained":[{"resourceType":"Patient","id":"w"}],"parameter":[{"name":"saved","valueString":"ok"}]}""", """{"resourceType":"Parameters","parameter":[{"name":"saved","valueString":"ok"}]}""", "Parameters", 1)]
    [InlineData("""{"resourceType":"Patient","id":"p","_id":{"id":"marker","privateKey":{"reference":"Patient/w"}}}""", """{"resourceType":"Patient","id":"p","_id":{"id":"marker"}}""", "Patient._id", 1)]
    [InlineData("""{"resourceType":"Patient","id":"p","_id":{"privateKey":false}}""", """{"resourceType":"Patient","id":"p"}""", "Patient._id", 1)]
    [InlineData("""{"resourceType":"Patient","id":"p","_id":{"extension":[{"privateKey":false}]}}""", """{"resourceType":"Patient","id":"p"}""", "Patient._id.extension", 1)]
    [InlineData("""{"resourceType":"Patient","meta":{"profile":["urn:a","urn:b"],"_profile":[{"privateKey":null},{"id":"ok"}]}}""", """{"resourceType":"Patient","meta":{"profile":["urn:a","urn:b"],"_profile":[null,{"id":"ok"}]}}""", "Patient.meta._profile", 1)]
    [InlineData("""{"resourceType":"Observation","subject":{"reference":"Patient/live","privateKey":{"reference":"Patient/w"}}}""", """{"resourceType":"Observation","subject":{"reference":"Patient/live"}}""", "Observation.subject", 1)]
    [InlineData("""{"resourceType":"Observation","valueReference":{"display":"ok"},"_subject":{"id":"marker"}}""", """{"resourceType":"Observation"}""", "Observation", 2)]
    [InlineData("""{"resourceType":"Observation","meta":{"security":[{"code":"R","privateKey":"sample"}]}}""", """{"resourceType":"Observation","meta":{"security":[{"code":"R"}]}}""", "Observation.meta.security", 1)]
    [InlineData("""{"resourceType":"Bundle","type":"collection","entry":[{"privateKey":{"reference":"Patient/w"},"resource":{"resourceType":"Patient","id":"p"}}]}""", """{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","id":"p"}}]}""", "Bundle.entry", 1)]
    [InlineData("""{"resourceType":"Parameters","parameter":[{"name":"data","resource":{"resourceType":"Observation","status":"final","privateKey":{"reference":"Patient/w"}}}]}""", """{"resourceType":"Parameters","parameter":[{"name":"data","resource":{"resourceType":"Observation","status":"final"}}]}""", "Observation", 1)]
    [InlineData("""{"resourceType":"Observation","subject":{"reference":"#p"},"contained":[{"resourceType":"Patient","id":"p","privateKey":{"reference":"Patient/w"}}]}""", """{"resourceType":"Observation","subject":{"reference":"#p"},"contained":[{"resourceType":"Patient","id":"p"}]}""", "Patient", 1)]
    [InlineData("""{"resourceType":"Observation","status":"final","privateKey":1,"privateKey":2}""", """{"resourceType":"Observation","status":"final"}""", "Observation", 2)]
    public void GivenUnknownSuppliedKeys_WhenBuilding_ThenOnlyKnownContentIsPublished(string input, string expected, string position, int removed)
    {
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        var supplied = JsonNode.Parse(input)!.AsObject();
        builder.AddEntry(supplied, WriterSession.Origin);
        var resource = builder.Build()["entry"].ShouldNotBeNull().AsArray().ShouldHaveSingleItem()!["resource"];
        resource.ShouldBeJson(expected);
        supplied.ToJsonString().ShouldBe(input);
        session.Issues.Count.ShouldBe(removed);
        session.Issues.ShouldAllBe(i => i.Code == FhirConnectIssueCodes.FhirSchema && i.Severity == FhirConnectIssueSeverity.Warning
            && i.FhirPath == position && i.File == "test.yml" && i.Line == 3 && i.Column == 5
            && !i.Message.Contains("private", StringComparison.OrdinalIgnoreCase) && !i.Message.Contains("Patient/w", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenAClrBackedComplexValue_WhenAdding_ThenTheOpaqueValueRefusesTheEntry()
    {
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        var supplied = new JsonObject
        {
            ["resourceType"] = "Observation",
            ["subject"] = JsonValue.Create(new { display = "ok", privateKey = new { reference = "Patient/w" } }),
        };
        builder.AddEntry(supplied, WriterSession.Origin);
        // A structured CLR value is opaque: what it serializes to cannot be shown faithful, so it is not projected.
        builder.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        session.SingleIssue().FhirPath.ShouldBe("Bundle.entry.resource");
    }

    [Fact]
    public void GivenAWithheldTarget_WhenProjectingUnknownAndCheckingKnownFields_ThenTheOwnerKeepsOnlyItsKnownLiveContent()
    {
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddInlineEntry("Patient", WriterSession.Origin, "w").ShouldNotBeNull(); // Empty, hence not published.
        builder.AddEntry(JsonNode.Parse("""
            {"resourceType":"Observation","status":"final","privateKey":{"reference":"Patient/w"},
             "focus":[{"reference":"Patient/w"},{"reference":"Patient/live"}]}
            """)!.AsObject(), WriterSession.Origin);
        var member = builder.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"];
        member.ShouldBeJson("""{"resourceType":"Observation","status":"final","focus":[{"reference":"Patient/live"}]}""");
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.FhirSchema && i.FhirPath == "Observation").ShouldBe(1);
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.focus.reference").ShouldBe(1);
    }

    // Toolkit lead e4: removing a pruned Reference from primitive metadata nulls its slot; it never shifts a later
    // metadata object onto another value of the primitive array.
    [Theory]
    [InlineData("""[{"id":"x"},null,{"id":"z","extension":[{"url":"urn:test","valueReference":{"reference":"#missing"}}]}]""", """[{"id":"x"},null,{"id":"z"}]""")]
    [InlineData("""[{"extension":[{"url":"urn:test","valueReference":{"reference":"#missing"}}]},null,{"id":"z"}]""", """[null,null,{"id":"z"}]""")]
    public void GivenAlignedPrimitiveMetadata_WhenAReferenceInItIsPruned_ThenLaterMetadataKeepsItsIndex(string metadata, string expected)
    {
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(JsonNode.Parse($$"""{"resourceType":"Patient","name":[{"given":["a","b","c"],"_given":{{metadata}}}]}""")!.AsObject(), WriterSession.Origin);

        builder.Build()["entry"]![0]!["resource"]!["name"]![0]!["_given"].ShouldBeJson(expected);
        session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.UnresolvedReference);
    }
}
