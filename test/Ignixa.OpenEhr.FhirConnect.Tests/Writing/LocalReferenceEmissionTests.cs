// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class LocalReferenceEmissionTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenMultipleAliases_WhenALinkIsReplaced_ThenTheOldIdAndAllItsReferencesAreRetired(bool withholdBeforeReplacement)
    {
        var writer = _session.Create("Observation");
        var first = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, first.Root, "status", "final");
        var link = _session.Resolve(writer, writer.Root, "hasMember");
        writer.SetReference(link, first).ShouldBeTrue();
        writer.SetReference(_session.Resolve(writer, writer.Root, "derivedFrom"), first).ShouldBeTrue();
        _session.Write(writer, writer.Root, "focus.reference", "#1");
        _session.Write(writer, writer.Root, "focus.display", "sample display");
        if (withholdBeforeReplacement)
        {
            writer.SetPrimitive(_session.Resolve(writer, first.Root, "meta.security"), "TEST").ShouldBeFalse();
        }

        var second = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, second.Root, "status", "registered");
        writer.SetReference(link, second, replaceContent: true).ShouldBeTrue();
        if (withholdBeforeReplacement)
        {
            writer.Build().ShouldBeNull(); // A replacement cannot reinstate the withdrawn top-level owner.
            _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(1);
            return;
        }

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Observation","id":"2","status":"registered"}],"hasMember":[{"reference":"#2"}]}
            """);
        var drops = _session.Issues.Where(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ToArray();
        drops.Select(i => i.FhirPath).ShouldBe(["Observation.hasMember.reference", "Observation.derivedFrom.reference", "Observation.focus.reference"], ignoreOrder: true);
        drops.ShouldAllBe(i => i.File == "test.yml" && i.Line == 3 && !i.Message.Contains("sample display") && !i.Message.Contains("#1"));
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "The generated replacement sequences must be reproducible.")]
    public void GivenSeededDisplacements_WhenSeveralLiteralsNameEachId_ThenOnlyTheLastTargetAndItsAliasesSurvive()
    {
        var random = new Random(71027);
        for (var trial = 0; trial < 40; trial++)
        {
            _session.Issues.Clear();
            var writer = _session.Create("Observation");
            var link = _session.Resolve(writer, writer.Root, "hasMember");
            var count = random.Next(2, 8);
            var labelFailure = trial % 3 == 0 ? random.Next(1, count) : 0;
            var drops = 0;
            var kept = 0;
            for (var ordinal = 1; ordinal <= count; ordinal++)
            {
                var target = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
                _session.Write(writer, target.Root, "status", "final");
                writer.SetReference(link, target, replaceContent: true).ShouldBeTrue();
                kept = random.Next(2, 5);
                for (var alias = 0; alias < kept; alias++)
                {
                    var literal = _session.Resolve(writer, writer.Root, "focus", createNew: true);
                    _session.Write(writer, literal, "reference", $"#{ordinal}");
                    _session.Write(writer, literal, "display", $"alias-{ordinal}");
                }

                if (ordinal != count)
                {
                    drops += kept + 1;
                    if (ordinal == labelFailure)
                    {
                        writer.SetPrimitive(_session.Resolve(writer, target.Root, "meta.security"), "TEST").ShouldBeFalse();
                    }
                }
            }

            if (labelFailure != 0)
            {
                writer.Build().ShouldBeNull();
                _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(1);
                continue;
            }

            var resource = writer.Build().ShouldNotBeNull();
            ((string?)resource["contained"]!.AsArray().ShouldHaveSingleItem()!["id"]).ShouldBe($"{count}");
            var aliases = resource["focus"]!.AsArray();
            aliases.Count.ShouldBe(kept);
            aliases.ShouldAllBe(r => (string?)r!["reference"] == $"#{count}" && (string?)r["display"] == $"alias-{count}");
            _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(drops);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void GivenTwoContainedTargets_WhenOneIsDisplaced_ThenALiteralCannotBeRedirectedToTheOther(bool displaceFirst, bool conflictingWrittenId)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "focus.reference", "#1");
        for (var i = 0; i < 2; i++)
        {
            var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
            var link = _session.Resolve(writer, writer.Root, "hasMember", createNew: true);
            writer.SetReference(link, child).ShouldBeTrue();
            _session.Write(writer, child.Root, "status", "final");
            if ((i == 0) == displaceFirst)
            {
                if (conflictingWrittenId)
                {
                    _session.Write(writer, child.Root, "id", "1");
                }

                writer.SetReference(link, writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull(), replaceContent: true).ShouldBeTrue();
            }
        }

        var resource = writer.Build().ShouldNotBeNull();
        resource.ContainsKey("focus").ShouldBe(!displaceFirst && !conflictingWrittenId);
        var id = displaceFirst ? "2" : "1";
        ((string?)resource["contained"]![0]!["id"]).ShouldBe(id);
        ((string?)resource["hasMember"]![0]!["reference"]).ShouldBe("#" + id);
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(displaceFirst || conflictingWrittenId ? 2 : 1);
    }

    [Fact]
    public void GivenALiteralToAPopulatedTarget_WhenAnEarlierSchemaLinkIsAddedBeforeRetirement_ThenTheLiteralDoesNotMove()
    {
        var writer = _session.Create("Observation");
        var first = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, first.Root, "status", "final");
        var original = _session.Resolve(writer, writer.Root, "derivedFrom");
        writer.SetReference(original, first).ShouldBeTrue();
        _session.Write(writer, writer.Root, "focus.reference", "#1");
        var second = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, second.Root, "status", "registered");
        writer.SetReference(_session.Resolve(writer, writer.Root, "hasMember"), second).ShouldBeTrue();
        writer.SetReference(original, writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull(), replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Observation","id":"2","status":"registered"}],"hasMember":[{"reference":"#2"}]}
            """);
    }

    [Fact]
    public void GivenAResolvedLiteral_WhenReplacedByALink_ThenTheDisplacedTargetAndItsOtherAliasesAreRemoved()
    {
        var writer = _session.Create("Observation");
        var first = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, first.Root, "status", "final");
        writer.SetReference(_session.Resolve(writer, writer.Root, "derivedFrom"), first).ShouldBeTrue();
        _session.Write(writer, writer.Root, "focus.reference", "#1");
        var replaced = _session.Resolve(writer, writer.Root, "hasMember");
        _session.Write(writer, replaced, "reference", "#1");
        var second = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, second.Root, "status", "registered");
        writer.SetReference(replaced, second, replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Observation","id":"2","status":"registered"}],"hasMember":[{"reference":"#2"}]}
            """);
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(3);
    }

    [Fact]
    public void GivenAnUnboundLiteral_WhenItsReferenceIsReplaced_ThenTheReplacementCannotTakeItsId()
    {
        var writer = _session.Create("Observation");
        var replaced = _session.Resolve(writer, writer.Root, "hasMember");
        _session.Write(writer, replaced, "reference", "#1");
        _session.Write(writer, writer.Root, "focus.reference", "#1");
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, child.Root, "status", "final");
        writer.SetReference(replaced, child, replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Observation","id":"2","status":"final"}],"hasMember":[{"reference":"#2"}]}
            """);
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(2);
    }

    [Fact]
    public void GivenAChildWithOnlyForbiddenMetadata_WhenALiteralObservesTheFirstId_ThenOnlyPopulatedTargetsAreNumbered()
    {
        var writer = _session.Create("Observation");
        var empty = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, empty.Root, "meta.versionId", "test");
        writer.SetReference(_session.Resolve(writer, writer.Root, "hasMember"), empty).ShouldBeTrue();
        var live = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, live.Root, "status", "final");
        writer.SetReference(_session.Resolve(writer, writer.Root, "derivedFrom"), live).ShouldBeTrue();
        _session.Write(writer, writer.Root, "focus.reference", "#1");

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Observation","id":"1","status":"final"}],
             "focus":[{"reference":"#1"}],"derivedFrom":[{"reference":"#1"}]}
            """);
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Fact]
    public void GivenAFailedReplacement_WhenBuilding_ThenTheOriginalTargetAndAliasesAreNotRetired()
    {
        var writer = _session.Create("Observation");
        var original = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, original.Root, "status", "final");
        var link = _session.Resolve(writer, writer.Root, "hasMember");
        writer.SetReference(link, original).ShouldBeTrue();
        _session.Write(writer, writer.Root, "focus.reference", "#1");
        var refused = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(link, refused, replaceContent: true).ShouldBeFalse();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Observation","id":"1","status":"final"}],
             "focus":[{"reference":"#1"}],"hasMember":[{"reference":"#1"}]}
            """);
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Fact]
    public void GivenAFaultDuringAContainedLabelWrite_WhenTheCallerLaterBuilds_ThenTheEntireOwnerStaysWithheld()
    {
        var writer = _session.Create("Observation");
        var target = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, target.Root, "status", "final");
        _session.Write(writer, target.Root, "meta.versionId", "sample");
        writer.SetReference(_session.Resolve(writer, writer.Root, "hasMember"), target).ShouldBeTrue();
        var label = _session.Resolve(writer, target.Root, "meta.security");
        writer.Journal.BeforeRecord = () => throw new InvalidOperationException("injected");
        Should.Throw<InvalidOperationException>(() => writer.SetValue(label, "Coding", new JsonObject { ["code"] = "TEST" }, null));
        writer.Journal.BeforeRecord = null;

        writer.Build().ShouldBeNull();
    }

    [Fact]
    public void GivenALiteralInDiscardedMetadata_WhenItsTargetIsDisplaced_ThenEveryAliasIsRemovedAndReported()
    {
        var writer = _session.Create("Observation");
        var first = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, first.Root, "status", "final");
        writer.SetReference(_session.Resolve(writer, writer.Root, "derivedFrom"), first).ShouldBeTrue();
        var replaced = _session.Resolve(writer, writer.Root, "hasMember");
        var metadata = JsonNode.Parse("""{"extension":[{"url":"urn:test","valueReference":{"reference":"#1"}}]}""")!.AsObject();
        writer.SetValue(_session.Resolve(writer, replaced, "display"), "string", JsonValue.Create("sample"), metadata).ShouldBeTrue();
        var second = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, second.Root, "status", "registered");
        writer.SetReference(replaced, second, replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Observation","id":"2","status":"registered"}],"hasMember":[{"reference":"#2"}]}
            """);
        _session.Issues.Where(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).Select(i => i.FhirPath).ShouldBe(
            ["Observation.hasMember._display.extension.valueReference.reference", "Observation.derivedFrom.reference"], ignoreOrder: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAReferenceInPrimitiveMetadata_WhenEmitting_ThenItsWholeValueIsCheckedInTheOwnersNamespace(bool prebuilt)
    {
        var metadata = JsonNode.Parse("""{"extension":[{"url":"urn:sample","valueReference":{"reference":"#missing","display":"sample display"}}]}""")!.AsObject();
        var bundle = new FhirBundleBuilder(_session.Issues);
        if (prebuilt)
        {
            bundle.AddEntry(new JsonObject { ["resourceType"] = "Observation", ["status"] = "final", ["_status"] = metadata }, WriterSession.Origin);
        }
        else
        {
            var writer = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
            writer.SetValue(_session.Resolve(writer, writer.Root, "status"), "code", JsonValue.Create("final"), metadata).ShouldBeTrue();
        }

        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"missing","active":true}],"subject":{"reference":"#missing"}}""")!.AsObject(), WriterSession.Origin);
        var entries = bundle.Build()["entry"]!.AsArray();
        entries[0]!["resource"]!.AsObject().ContainsKey("_status").ShouldBeFalse();
        ((string?)entries[1]!["resource"]!["subject"]!["reference"]).ShouldBe("#missing");
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.UnresolvedReference, "Observation._status.extension.valueReference.reference"));
        issue.Message.ShouldNotContain("missing");
        issue.Message.ShouldNotContain("sample display");
    }

    [Fact]
    public void GivenOnlyADanglingReferenceAndALiftedLabel_WhenEmitting_ThenNoOwnerIsManufactured()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "focus.reference", "#missing");
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(_session.Resolve(writer, writer.Root, "hasMember"), child).ShouldBeTrue();
        _session.Write(writer, child.Root, "meta.security.code", "TEST");

        writer.Build().ShouldBeNull();
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.FhirSchema && i.Message.Contains("no container to protect"));
    }

    [Fact]
    public void GivenNestedExtensions_WhenTheirOnlyValueReferenceIsDropped_ThenOnlyExtensionsWithContentSurvive()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(JsonNode.Parse("""
            {"resourceType":"Observation","status":"final","modifierExtension":[
                {"url":"urn:outer","id":"outer","extension":[
                    {"url":"urn:inner","valueReference":{"reference":"#missing"}}]},
                {"url":"urn:sibling","extension":[
                    {"url":"urn:bad","valueReference":{"reference":"#missing"}},
                    {"url":"urn:kept","_valueString":{"id":"element"}}]}]}
            """)!.AsObject(), WriterSession.Origin);

        bundle.Build()["entry"]![0]!["resource"]!["modifierExtension"].ShouldBeJson("""
            [{"url":"urn:sibling","extension":[{"url":"urn:kept","_valueString":{"id":"element"}}]}]
            """);
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(2);
    }

    [Fact]
    public void GivenAnExtensionWithAWriterLink_WhenTheLinkedTargetIsDisplaced_ThenNoUrlOnlyExtensionIsEmitted()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var refValue = _session.Resolve(writer, writer.Root, "extension.where(url='urn:sample').value.ofType(Reference)");
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(refValue, child).ShouldBeTrue();
        var member = _session.Resolve(writer, writer.Root, "hasMember");
        writer.SetReference(member, child).ShouldBeTrue();
        writer.SetReference(member, writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull(), replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(2);
    }

    [Fact]
    public void GivenAChildWhoseOnlyContentIsADanglingReference_WhenEmitting_ThenItsIncomingReferenceIsAlsoRemoved()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, child.Root, "focus.reference", "#missing");
        var member = _session.Resolve(writer, writer.Root, "hasMember");
        _session.Write(writer, member, "display", "sample display");
        writer.SetReference(member, child).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(2);
    }

    [Fact]
    public void GivenMetadataAddedToAnExistingPrimitive_WhenItsReferenceIsOmitted_ThenTheMetadataWriteIsReported()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var origin = new FhirWriteOrigin("metadata mapping", new Model.SourceLocation("metadata.yml", 7, 3), "metadata", "/source");
        var target = writer.Resolve(writer.Root, "status", false, origin).ShouldNotBeNull();
        var metadata = JsonNode.Parse("""{"extension":[{"url":"urn:sample","valueReference":{"reference":"#missing"}}]}""")!.AsObject();
        writer.SetValue(target, "code", JsonValue.Create("final"), metadata).ShouldBeTrue();

        writer.Build().ShouldNotBeNull();
        var issue = _session.SingleIssue();
        (issue.MappingName, issue.File, issue.Line, issue.Column, issue.OpenEhrPath).ShouldBe(("metadata", "metadata.yml", 7, 3, "/source"));
    }

    [Fact]
    public void GivenALinkInsideAnUnresolvedReference_WhenTheReferenceIsRemoved_ThenItsOrphanedContainedResourceIsNotReleased()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var focus = _session.Resolve(writer, writer.Root, "focus");
        _session.Write(writer, focus, "reference", "#missing");
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, child.Root, "status", "final");
        writer.SetReference(_session.Resolve(writer, focus, "extension.value.ofType(Reference)"), child).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
    }
}
