// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// R4 dom-5: a contained resource carries no security label. As the writer does, a supplied entry's contained labels
/// are moved whole to the resource that contains them, so they keep protecting the data that ships with it.
/// </summary>
public class SuppliedContainedLabelTests
{
    private const string Label = """{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R","display":"restricted","extension":[{"url":"urn:sample","valueString":"v"}]}""";

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenALabelledContainedResource_WhenAddingTheOwner_ThenTheWholeCodingMovesToTheOwner()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource($$"""
            {"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"#p"},
             "contained":[{"resourceType":"Patient","id":"p","meta":{"security":[{{Label}}]},"active":true}]}
            """), WriterSession.Origin);

        bundle.Build()["entry"]![0]!["resource"].ShouldBeJson($$"""
            {"resourceType":"Observation","id":"o","meta":{"security":[{{Label}}]},"status":"final","subject":{"reference":"#p"},
             "contained":[{"resourceType":"Patient","id":"p","active":true}]}
            """);
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirSchema, "Patient.meta.security", 3));
        issue.Message.ShouldNotContain("restricted");
    }

    [Fact]
    public void GivenOwnerLabels_WhenLifting_ThenTheyStayFirstAndOnlyAnEntirelyEqualCodingIsNotRepeated()
    {
        const string Other = """{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R","display":"other display"}""";
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource($$"""
            {"resourceType":"Observation","meta":{"versionId":"1","security":[{{Label}}],"tag":[{"code":"t"}]},"status":"final",
             "subject":{"reference":"#p"},"contained":[
               {"resourceType":"Patient","id":"p","meta":{"versionId":"2","security":[{{Label}},{{Other}}]},"active":true},
               {"resourceType":"Device","id":"d","meta":{"security":[{{Other}}]},"status":"active"}]}
            """), WriterSession.Origin);

        bundle.Build()["entry"]![0]!["resource"].ShouldBeJson($$"""
            {"resourceType":"Observation","meta":{"versionId":"1","security":[{{Label}},{{Other}}],"tag":[{"code":"t"}]},"status":"final",
             "subject":{"reference":"#p"},"contained":[
               {"resourceType":"Patient","id":"p","active":true},
               {"resourceType":"Device","id":"d","status":"active"}]}
            """);
        _session.Issues.Select(i => i.FhirPath).ShouldBe(["Patient.meta.security", "Patient.meta.security", "Device.meta.security", "Patient.meta.versionId"]);
    }

    [Theory]
    [InlineData("""{"code":"R"}""")]
    [InlineData("""[{"code":"R"},"not a Coding"]""")]
    [InlineData("""[{"code":"R"},null]""")]
    [InlineData("""[{"code":"R"}],"security":[{"code":"V"}]""")]
    public void GivenAContainedLabelThatCannotMoveWhole_WhenAdding_ThenTheOwnerIsWithheld(string security)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource($$"""
            {"resourceType":"Observation","status":"final","subject":{"reference":"#p"},
             "contained":[{"resourceType":"Patient","id":"p","meta":{"security":{{security}}},"active":true}]}
            """), WriterSession.Origin);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin);

        bundle.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"].ShouldBeJson("""{"resourceType":"Patient","active":true}""");
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenANestedOwner_WhenItsContainedResourceIsLabelled_ThenTheLabelMovesToThatOwnerOnly(bool bundleMember)
    {
        var owner = $$"""
            {"resourceType":"Observation","status":"final","subject":{"reference":"#p"},
             "contained":[{"resourceType":"Patient","id":"p","meta":{"security":[{{Label}}]},"active":true}]}
            """;
        var outer = bundleMember
            ? $$"""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{{owner}}}]}"""
            : $$"""{"resourceType":"Parameters","parameter":[{"name":"data","resource":{{owner}}}]}""";
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource(outer), WriterSession.Origin);

        var published = bundle.Build()["entry"]![0]!["resource"]!;
        published.AsObject().ContainsKey("meta").ShouldBeFalse();
        var nested = bundleMember ? published["entry"]![0]!["resource"]! : published["parameter"]![0]!["resource"]!;
        nested["meta"].ShouldBeJson($$"""{"security":[{{Label}}]}""");
        nested["contained"]![0].ShouldBeJson("""{"resourceType":"Patient","id":"p","active":true}""");
    }

    [Fact]
    public void GivenALiftedLabelLostToPruning_WhenBuilding_ThenTheOwnerIsWithheldNotReleasedUnlabelled()
    {
        // The moved Coding's own Reference names a missing contained resource: pruning changes it, so the label
        // committed to the owner is no longer intact and the owner (with its contained data) is withheld.
        const string Linked = """{"code":"R","extension":[{"url":"urn:sample","valueReference":{"reference":"#absent"}}]}""";
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource($$"""
            {"resourceType":"Observation","status":"final","subject":{"reference":"#p"},
             "contained":[{"resourceType":"Patient","id":"p","meta":{"security":[{{Linked}}]},"active":true}]}
            """), WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.FhirPath == "Observation.meta.security");
    }

    [Fact]
    public void GivenManyDistinctContainedLabels_WhenLifting_ThenDeduplicationIsNotQuadratic()
    {
        // 20,000 distinct Codings: comparing each with every kept one would take 200 million full comparisons.
        const int Count = 20_000;
        var codings = new JsonArray([.. Enumerable.Range(0, Count).Select(i => (JsonNode)new JsonObject { ["system"] = "urn:s", ["code"] = "c" + i })]);
        codings.Add(new JsonObject { ["system"] = "urn:s", ["code"] = "c0" }); // One entire duplicate, not repeated.
        var owner = new JsonObject
        {
            ["resourceType"] = "Observation", ["status"] = "final", ["subject"] = new JsonObject { ["reference"] = "#p" },
            ["contained"] = new JsonArray(new JsonObject { ["resourceType"] = "Patient", ["id"] = "p", ["meta"] = new JsonObject { ["security"] = codings } }),
        };
        var bundle = new FhirBundleBuilder(_session.Issues);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        bundle.AddEntry(owner, WriterSession.Origin);
        var labels = bundle.Build()["entry"]![0]!["resource"]!["meta"]!["security"]!.AsArray();

        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        labels.Count.ShouldBe(Count);
    }

    private static JsonObject Resource(string json) => JsonNode.Parse(json)!.AsObject();
}
