// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The collection Bundle of a conversion: entries in add order; a caller-supplied logical id becomes the resource id
/// (winning over a mapping-written one, with a warning) and a caller-supplied absolute fullUrl the entry's fullUrl.
/// </summary>
public class FhirBundleBuilderTests
{
    private const string Uuid = "6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b";

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenOnlyALiftedLabel_WhenBuildingTheBundle_ThenTheOtherwiseEmptyOwnerIsOmitted()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var writer = bundle.AddInlineEntry("DiagnosticReport", WriterSession.Origin, logicalId: "empty-owner").ShouldNotBeNull();
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, child.Root, "meta.security.code", "R");
        writer.SetReference(_session.Resolve(writer, writer.Root, "result"), child).ShouldBeTrue();
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","active":true}}]}""");
        var issue = _session.SingleIssue();
        issue.FhirPath.ShouldBe("Observation.meta.security");
        issue.Message.ShouldNotContain("moved");
    }

    [Theory]
    [InlineData("file:/C:/fixtures/sample.json")]
    [InlineData("file:/fixtures/sample.json")]
    [InlineData("file:///C:/fixtures/sample.json")]
    [InlineData("file://host/fixtures/sample.json")]
    [InlineData("file:/C:/fixtures/sample%3Fcache=1.json")]
    [InlineData("file://host/fixtures/sample%23part.json")]
    [InlineData("file:///")]
    [InlineData("file://[::1]/fixtures/sample.json")]
    public void GivenAnExplicitFileUri_WhenBuilding_ThenItsOriginalSpellingIsPreserved(string fullUrl)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin, fullUrl: fullUrl);

        ((string?)bundle.Build()["entry"]![0]!["fullUrl"]).ShouldBe(fullUrl);
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("file:/C:/fixtures/sample.json?cache=1")]
    [InlineData("file:/C:/fixtures/sample.json#part")]
    [InlineData("file:///C:/fixtures/sample.json?")]
    [InlineData("FILE://host/fixtures/sample.json#")]
    [InlineData("file://host")]
    [InlineData("file://user@host/fixtures/sample.json")]
    [InlineData("file://host:80/fixtures/sample.json")]
    [InlineData("file://host//fixtures/sample.json")]
    public void GivenAFullUrlOutsideTheFileUriGrammar_WhenBuilding_ThenOnlyTheFullUrlIsOmitted(string fullUrl)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin, fullUrl: fullUrl);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","active":true}}]}""");
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath, issue.File, issue.Line).ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl", "test.yml", 3));
    }

    [Fact]
    public void GivenUnicodeInAFullUrl_WhenBuilding_ThenOnlyThePercentEncodedSpellingIsAccepted()
    {
        const string Encoded = "https://example.org/caf%C3%A9";
        var bundle = new FhirBundleBuilder(_session.Issues);
        var resource = Resource("""{"resourceType":"Patient","active":true}""");
        bundle.AddEntry(resource, WriterSession.Origin, fullUrl: "https://example.org/café");
        bundle.AddEntry(resource, WriterSession.Origin, fullUrl: Encoded);

        var entries = bundle.Build()["entry"]!.AsArray();
        entries[0]!.AsObject().ContainsKey("fullUrl").ShouldBeFalse();
        ((string?)entries[1]!["fullUrl"]).ShouldBe(Encoded);
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl"));
    }

    [Theory]
    [InlineData(@"C:\path")]
    [InlineData("C:/path")]
    [InlineData(@"\\host\share\sample.json")]
    [InlineData("//host/share/sample.json")]
    public void GivenABareWindowsPath_WhenBuilding_ThenTheEntryIsKeptWithoutAFullUrl(string path)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin, fullUrl: path);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","active":true}}]}""");
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl"));
    }

    [Fact]
    public void GivenNoEntries_WhenBuilding_ThenAnEmptyCollectionBundle()
    {
        new FhirBundleBuilder(_session.Issues).Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
    }

    [Fact]
    public void GivenEntriesWithAndWithoutIdentity_WhenBuilding_ThenIdAndFullUrlAppearOnlyWhereSupplied()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var observation = Resource("""{"resourceType":"Observation","status":"final"}""");

        bundle.AddEntry(Resource("""{"resourceType":"DiagnosticReport","status":"final"}"""), WriterSession.Origin);
        bundle.AddEntry(observation, WriterSession.Origin, Uuid, FhirBundleBuilder.UuidFullUrl(Uuid.ToUpperInvariant()));
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin, logicalId: "p-1.a");
        bundle.AddEntry(Resource("""{"resourceType":"Device","status":"active"}"""), WriterSession.Origin, "d1", "https://example.org/fhir/Device/d1");
        observation["status"] = "changed after adding";

        bundle.Build().ShouldBeJson($$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"DiagnosticReport","status":"final"}},
              {"fullUrl":"urn:uuid:{{{Uuid}}}","resource":{"resourceType":"Observation","id":"{{{Uuid}}}","status":"final"}},
              {"resource":{"resourceType":"Patient","id":"p-1.a","active":true}},
              {"fullUrl":"https://example.org/fhir/Device/d1","resource":{"resourceType":"Device","id":"d1","status":"active"}}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("has space", null)]
    [InlineData("under_score", null)]
    [InlineData("", null)]
    [InlineData("a0123456789012345678901234567890123456789012345678901234567890123", null)]
    [InlineData(null, "Patient/p1")]
    [InlineData(null, "not a uri")]
    [InlineData(null, "https://example.org/bad%")]
    [InlineData(null, "https://example.org/bad%2G")]
    [InlineData(null, "https://example.org/{unescaped}")]
    [InlineData(null, "https://example.org/fhir/Patient/p 1")]
    [InlineData(null, "https://example.org/fhir/Patient/p1/_history/2")]
    [InlineData(null, "https://example.org/fhir/Patient/p1/%5Fhistory/2")]
    [InlineData(null, "urn:uuid:not-a-uuid")]
    [InlineData(null, "urn:uuid:6F1A2B3C-4D5E-4F60-8A7B-9C0D1E2F3A4B")]
    [InlineData(null, "urn:oid:1.2.x")]
    [InlineData(null, "URN:UUID:not-a-uuid")]
    [InlineData(null, "urn:UuId:6F1A2B3C-4D5E-4F60-8A7B-9C0D1E2F3A4B")]
    [InlineData(null, "UrN:OiD:1.02.3")]
    public void GivenInvalidLogicalIdOrFullUrl_WhenAdding_ThenInvalidValueIssueAndTheEntryIsKeptWithoutIt(string? logicalId, string? fullUrl)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin, logicalId, fullUrl);

        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.File, issue.Line).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.InvalidValue, "test.yml", 3));
        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","active":true}}]}""");
    }

    [Theory]
    [InlineData(true, "bad_id", null)]
    [InlineData(false, "bad_id", null)]
    [InlineData(true, null, "mapped")]
    [InlineData(false, null, "mapped")]
    [InlineData(true, "assigned", "assigned")]
    [InlineData(false, "assigned", "assigned")]
    public void GivenAnExistingId_WhenApplyingAStandaloneOverride_ThenOnlyAnInvalidOverrideOmitsTheIdAndMetadata(bool inline, string? requested, string? expected)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        const string FullUrl = "urn:uuid:" + Uuid;
        var metadata = Resource("""{"id":"mark","extension":[{"url":"urn:test","valueReference":{"reference":"#missing"}}]}""");
        if (inline)
        {
            var writer = bundle.AddInlineEntry("Patient", WriterSession.Origin, requested, FullUrl).ShouldNotBeNull();
            writer.SetValue(_session.Resolve(writer, writer.Root, "id"), "id", JsonValue.Create("mapped"), metadata).ShouldBeTrue();
            _session.Write(writer, writer.Root, "active", "true");
        }
        else
        {
            var supplied = new JsonObject { ["resourceType"] = "Patient", ["id"] = "mapped", ["_id"] = metadata, ["active"] = true };
            bundle.AddEntry(supplied, WriterSession.Origin, requested, FullUrl);
            ((string?)supplied["id"]).ShouldBe("mapped");
        }

        var entry = bundle.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!;
        ((string?)entry["fullUrl"]).ShouldBe(FullUrl);
        var resource = entry["resource"]!.AsObject();
        ((string?)resource["id"]).ShouldBe(expected);
        resource.ContainsKey("_id").ShouldBe(expected is not null);
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(expected is null ? 0 : 1);
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.InvalidValue && i.FhirPath == "Patient.id").ShouldBe(expected is null ? 1 : 0);
    }

    [Theory]
    [InlineData("supplied")]
    [InlineData("inline")]
    [InlineData("duplicate")]
    public void GivenAnInvalidOverrideOnAnOmittedEntry_WhenResolvingReferences_ThenNeitherIdIsABundleIdentity(string kind)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        if (kind == "inline")
        {
            var writer = bundle.AddInlineEntry("Patient", WriterSession.Origin, "bad_id").ShouldNotBeNull();
            _session.Write(writer, writer.Root, "id", "mapped");
            writer.SetPrimitive(_session.Resolve(writer, writer.Root, "meta.security.code"), "bad  code").ShouldBeFalse();
        }
        else
        {
            var supplied = Resource(kind == "duplicate"
                ? """{"resourceType":"Patient","id":"mapped","active":true,"active":false}"""
                : """{"resourceType":"Patient","id":"mapped","meta":{"versionId":false}}""");
            bundle.AddEntry(supplied, WriterSession.Origin, "bad_id");
        }

        var source = Resource("""{"resourceType":"Observation","focus":[{"reference":"Patient/mapped"},{"reference":"Patient/bad_id"}]}""");
        bundle.AddEntry(source, WriterSession.Origin);
        bundle.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"].ShouldBeJson(source.ToJsonString());
    }

    [Theory]
    [InlineData("https://example.org/Patient/p1?path=/_history/2")]
    [InlineData("https://example.org/Patient/p1#/_history/2")]
    public void GivenAQueryOrFragmentThatMentionsHistory_WhenAdding_ThenBdl8OmitsTheFullUrlAndKeepsTheEntry(string fullUrl)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"p1"}"""), WriterSession.Origin, fullUrl: fullUrl);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","id":"p1"}}]}""");
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl"));
    }

    [Theory]
    [InlineData("URN:UUID:" + Uuid, "URN:UUID:" + Uuid + "?extra")]
    [InlineData("uRn:OiD:1.2.3", "uRn:OiD:1.2.3#extra")]
    public void GivenMixedCaseUrnPrefix_WhenValidating_ThenOnlyTheExactNamespaceSpecificValueIsAccepted(string valid, string invalid)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var resource = Resource("""{"resourceType":"Patient","id":"p1"}""");
        bundle.AddEntry(resource, WriterSession.Origin, fullUrl: valid);
        bundle.AddEntry(resource, WriterSession.Origin, fullUrl: invalid);

        var entries = bundle.Build()["entry"]!.AsArray();
        entries[0]!["fullUrl"]!.GetValue<string>().ShouldBe(valid);
        entries[1]!.AsObject().ContainsKey("fullUrl").ShouldBeFalse();
        _session.SingleIssue().FhirPath.ShouldBe("Bundle.entry.fullUrl");
    }

    [Fact]
    public void GivenResourceWithADifferentId_WhenAddedWithALogicalId_ThenTheCallerIdWinsWithAWarningThatEchoesNeither()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"written-id","active":true}"""), WriterSession.Origin, "caller-id");
        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"same","active":false}"""), WriterSession.Origin, "same");

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"caller-id","active":true}},
              {"resource":{"resourceType":"Patient","id":"same","active":false}}]}
            """);
        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath, issue.Line).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirConflict, "Patient.id", 3));
        issue.Message.ShouldNotContain("written-id");
        issue.Message.ShouldNotContain("caller-id");
    }

    [Fact]
    public void GivenInlineMappingThatWritesAnotherId_WhenBuilding_ThenTheEntryIdWinsWithAWarningAndBuildDoesNotThrow()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var inlineOrigin = new FhirWriteOrigin("mapping 'bpSlot'", new Model.SourceLocation("bp.yml", 7, 9));
        var observation = bundle.AddInlineEntry("Observation", inlineOrigin, "entry-id", FhirBundleBuilder.UuidFullUrl(Uuid)).ShouldNotBeNull();
        _session.Write(observation, observation.Root, "id", "mapped-id");
        _session.Write(observation, observation.Root, "status", "final");

        bundle.Build().ShouldBeJson($$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:{{{Uuid}}}","resource":{"resourceType":"Observation","id":"entry-id","status":"final"}}]}
            """);
        var issue = _session.SingleIssue();
        (issue.Code, issue.File, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.FhirConflict, "bp.yml", 7, 9));
        issue.Message.ShouldNotContain("mapped-id");
    }

    [Fact]
    public void GivenTwoEntriesWithTheSameFullUrl_WhenBuilding_ThenTheSecondLosesItWithAConflictAtItsOrigin()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var second = new FhirWriteOrigin("mapping 'second'", new Model.SourceLocation("second.yml", 4, 2));

        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin, fullUrl: FhirBundleBuilder.UuidFullUrl(Uuid));
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":false}"""), second, fullUrl: FhirBundleBuilder.UuidFullUrl(Uuid));

        bundle.Build().ShouldBeJson($$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:{{{Uuid}}}","resource":{"resourceType":"Patient","active":true}},
              {"resource":{"resourceType":"Patient","active":false}}]}
            """);
        var issue = _session.SingleIssue();
        (issue.Code, issue.File, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirConflict, "second.yml", "Bundle.entry.fullUrl"));
    }

    [Fact]
    public void GivenSameFullUrlWithDistinctVersionIds_WhenBuilding_ThenBothKeepIt()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        const string url = "https://example.org/fhir/Patient/p1";

        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1"}}"""), WriterSession.Origin, fullUrl: url);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2"}}"""), WriterSession.Origin, fullUrl: url);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2"}}"""), WriterSession.Origin, fullUrl: url);

        var entries = bundle.Build()["entry"]!.AsArray();
        entries.Select(entry => entry!.AsObject().ContainsKey("fullUrl")).ShouldBe([true, true, false]);
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
    }

    [Theory]
    [InlineData("""{"versionId":"private","versionId":"other"}""", true)]
    [InlineData("""{"versionId":"private","versionId":"other"}""", false)]
    [InlineData("""{"versionId":2}""", true)]
    [InlineData("""{"versionId":"invalid id"}""", true)]
    [InlineData("""{"versionId":null}""", true)]
    [InlineData("[]", true)]
    [InlineData("null", true)]
    public void GivenMalformedEntryMetadata_WhenBuilding_ThenOnlyThatEntryIsRefusedWithAPositionedIssue(string meta, bool withUrl)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        const string url = "https://example.org/fhir/Patient/p1";
        bundle.AddEntry(Resource($$"""{"resourceType":"Patient","id":"p1","meta":{{meta}}}"""), WriterSession.Origin, fullUrl: withUrl ? url : null);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"p1"}"""), WriterSession.Origin, fullUrl: url);

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[{"fullUrl":"https://example.org/fhir/Patient/p1","resource":{"resourceType":"Patient","id":"p1"}}]}
            """);
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath, issue.File, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirSchema, "Bundle.entry.resource.meta", "test.yml", 3));
        issue.Message.ShouldNotContain("private");
    }

    [Fact]
    public void GivenDuplicateResourceMetadataKeys_WhenAdding_ThenTheMalformedEntryIsReported()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource("""{"resourceType":"Patient","meta":{},"meta":{}}"""), WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath, issue.File, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirSchema, "Bundle.entry.resource", "test.yml", 3));
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","id":"p1"}""", null, "https://example.org/fhir/Patient/p2", 1)]
    [InlineData("""{"resourceType":"Patient","id":"p1"}""", null, "https://example.org/fhir/Observation/p1", 1)]
    [InlineData("""{"resourceType":"Patient"}""", null, "https://example.org/fhir/Patient/p1", 1)]
    [InlineData("""{"resourceType":"Patient","id":"old"}""", "new", "https://example.org/fhir/Patient/old", 2)]
    [InlineData("""{"resourceType":"Patient","id":"old"}""", "new", "HTTPS://server.example/Patient/old", 2)]
    [InlineData("""{"resourceType":"Patient","id":"p1"}""", null, "Http://server.example/fhir/Patient/p2?_format=json", 1)]
    public void GivenRestfulFullUrlThatDoesNotNameTheFinalResource_WhenBuilding_ThenTheFullUrlIsDroppedWithAConflict(string resource, string? logicalId, string fullUrl, int issues)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        bundle.AddEntry(Resource(resource), WriterSession.Origin, logicalId, fullUrl);

        bundle.Build()["entry"]![0]!.AsObject().ContainsKey("fullUrl").ShouldBeFalse();
        _session.Issues.Count.ShouldBe(issues);
        _session.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.FhirConflict && issue.FhirPath == "Bundle.entry.fullUrl");
    }

    [Fact]
    public void GivenRestfulFullUrlNamingTheFinalResource_WhenBuilding_ThenItIsKept()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var observation = bundle.AddInlineEntry("Observation", WriterSession.Origin, fullUrl: "https://example.org/fhir/Observation/o1").ShouldNotBeNull();
        _session.Write(observation, observation.Root, "id", "o1");
        _session.Write(observation, observation.Root, "status", "final");
        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"old"}"""), WriterSession.Origin, "new", "https://example.org/fhir/Patient/new");

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://example.org/fhir/Observation/o1","resource":{"resourceType":"Observation","id":"o1","status":"final"}},
              {"fullUrl":"https://example.org/fhir/Patient/new","resource":{"resourceType":"Patient","id":"new"}}]}
            """);
        _session.SingleIssue().FhirPath.ShouldBe("Patient.id");
    }

    [Fact]
    public void GivenInlineEntries_WhenBuilding_ThenTheyAreBuiltInAddOrderAndUnwrittenOnesAreLeftOut()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var first = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        bundle.AddInlineEntry("Observation", WriterSession.Origin, "unused").ShouldNotBeNull();
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin);
        var third = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(third, third.Root, "status", "amended");
        _session.Write(first, first.Root, "status", "final");

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final"}},
              {"resource":{"resourceType":"Patient","active":true}},
              {"resource":{"resourceType":"Observation","status":"amended"}}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenUnknownInlineType_WhenAdding_ThenFatalIssueAndNoWriter()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        bundle.AddInlineEntry("Foo", WriterSession.Origin).ShouldBeNull();

        (_session.SingleIssue().Severity, _session.SingleIssue().Code).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirSchema));
        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAnUnknownTypeAndAnInvalidLogicalId_WhenAdding_ThenNoIssueRepeatsTheSuppliedTypeText(bool supplied)
    {
        const string Type = "Secret<b>Text";
        var bundle = new FhirBundleBuilder(_session.Issues);

        if (supplied)
        {
            bundle.AddEntry(Resource($$"""{"resourceType":"{{Type}}","active":true}"""), WriterSession.Origin, logicalId: "not an id");
        }
        else
        {
            bundle.AddInlineEntry(Type, WriterSession.Origin, logicalId: "not an id").ShouldBeNull();
        }

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.ShouldNotBeEmpty();
        _session.Issues.ShouldAllBe(i => i.Line == 3 && !i.FhirPath!.Contains("Secret") && !i.Message.Contains("Secret"));
        _session.Issues.Select(i => i.FhirPath).ShouldBe(supplied ? ["Resource.id", "Bundle.entry.resource"] : ["Resource.resourceType"]);
    }

    [Fact]
    public void GivenBuiltBundle_WhenSerializingThroughIgnixa_ThenTheTextMatches()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource("""{"resourceType":"Observation","status":"final"}"""), WriterSession.Origin);

        FhirJson.ToJson(bundle.Build()).ShouldBe("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final"}}]}""");
    }

    [Fact]
    public void GivenMisuse_WhenCalling_ThenProgrammerErrorsThrow()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        Should.Throw<ArgumentNullException>(() => new FhirBundleBuilder(null!));
        Should.Throw<ArgumentNullException>(() => bundle.AddEntry(null!, WriterSession.Origin));
        Should.Throw<ArgumentNullException>(() => bundle.AddEntry(Resource("""{"resourceType":"Patient"}"""), null!));
        Should.Throw<ArgumentNullException>(() => bundle.AddInlineEntry(null!, WriterSession.Origin));
        Should.Throw<ArgumentException>(() => bundle.AddEntry(Resource("""{"status":"final"}"""), WriterSession.Origin));
        Should.Throw<ArgumentException>(() => FhirBundleBuilder.UuidFullUrl("p-1"));
        bundle.Build();
        Should.Throw<InvalidOperationException>(() => bundle.Build());
        Should.Throw<InvalidOperationException>(() => bundle.AddEntry(Resource("""{"resourceType":"Patient"}"""), WriterSession.Origin));
    }

    private static JsonObject Resource(string json) => JsonNode.Parse(json)!.AsObject();
}
