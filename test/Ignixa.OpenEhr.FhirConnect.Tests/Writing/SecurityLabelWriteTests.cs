// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Public writer API writes at a resource's security labels: a write that does not write its label fails closed.</summary>
public class SecurityLabelWriteTests
{
    private static readonly FhirWriteOrigin LabelOrigin = new("label mapping", new Model.SourceLocation("labels.yml", 11, 7), "label", "/source/label");

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("meta.where(security.code='R')", "Meta", "{}")]
    [InlineData("meta.where(security.code='R')", "Meta", """{"tag":[{}]}""")]
    [InlineData("meta.security", "Coding", "{}")]
    [InlineData("meta.security", "Coding", """{"extension":[{}]}""")]
    [InlineData("meta.security.where(code='R')", "Coding", "{}")]
    [InlineData("meta.security.extension.value.ofType(Reference)", "Reference", "{}")]
    public void GivenAnEmptyValue_WhenWrittenAtASecurityLabel_ThenTheWriteIsRefusedAndTheOwnerWithheld(string path, string fhirType, string json)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var target = writer.Resolve(writer.Root, path, false, LabelOrigin).ShouldNotBeNull();

        // F51 F-c, F55 F-k: the importer accepts an empty complex value as a no-op, which must not report a label
        // write as successful when no label was written.
        writer.SetValue(target, fhirType, JsonNode.Parse(json)!, null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
        _session.Issues.ShouldAllBe(issue => issue.MappingName == "label" && issue.Line == 11 && issue.Column == 7
            && issue.OpenEhrPath == "/source/label" && issue.FhirPath == "Observation." + path);
    }

    [Theory]
    [InlineData("meta.where(security.code='R')", null)]
    [InlineData("meta.security", null)]
    [InlineData("meta", "{}")]
    public void GivenASecuritySelectorThatIsOnlyResolved_WhenBuilding_ThenNoLabelIsRequired(string path, string? json)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var target = writer.Resolve(writer.Root, path, false, LabelOrigin).ShouldNotBeNull();
        if (json is not null)
        {
            // Without a security selector an empty Meta is an ordinary no-op.
            writer.SetValue(target, "Meta", JsonNode.Parse(json)!, null).ShouldBeTrue();
        }

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAPlainMetaHandleSharingAPendingSecuritySelector_WhenAnEmptyMetaIsWritten_ThenItIsRefusedConservatively()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        writer.Resolve(writer.Root, "meta.where(security.code='R')", false, LabelOrigin).ShouldNotBeNull();

        // Both handles address one pending Meta, whose population would write the selected label.
        var meta = writer.Resolve(writer.Root, "meta", false, LabelOrigin).ShouldNotBeNull();
        writer.SetValue(meta, "Meta", new JsonObject(), null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
    }

    [Theory]
    [InlineData("meta.security", "Coding", """{"code":"R"}""", "{}")]
    [InlineData("meta.security", "Coding", """{"code":"R"}""", """{"extension":[{}]}""")]
    [InlineData("meta.where(security.code='R')", "Meta", """{"versionId":"1"}""", "{}")]
    public void GivenAWrittenLabel_WhenAnEmptyValueIsWrittenThroughTheSameHandle_ThenTheWriteIsRefusedAndTheOwnerWithheld(string path, string fhirType, string first, string empty)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var target = writer.Resolve(writer.Root, path, false, LabelOrigin).ShouldNotBeNull();
        writer.SetValue(target, fhirType, JsonNode.Parse(first)!, null).ShouldBeTrue();

        // The submitted value decides, not the target's earlier state: this write itself wrote nothing.
        writer.SetValue(target, fhirType, JsonNode.Parse(empty)!, null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
    }

    [Theory]
    [InlineData("", "meta[0].security.code", true)]
    [InlineData("", "meta.first().security", true)]
    [InlineData("", "meta[0].tag", true)]
    [InlineData("meta", "[0].security", true)]
    [InlineData("", "code[0].text", false)]
    [InlineData("", "extension.value.ofType(Meta)[0].security", false)]
    public void GivenARefusedPublicTargetThatStopsParsingAtTheResourceMeta_WhenResolving_ThenTheOwnerIsWithheldConservatively(string parent, string path, bool withheld)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var start = parent.Length == 0 ? writer.Root : writer.Resolve(writer.Root, parent, false, LabelOrigin).ShouldNotBeNull();

        // Whether the unparsed rest named a label is unknown, and the grammar does not admit either spelling: a refused
        // write target at the resource's own Meta is a write failure, classified conservatively (p10, D6).
        writer.Resolve(start, path, false, LabelOrigin).ShouldBeNull();

        (writer.Build() is null).ShouldBe(withheld);
        _session.Issues.Select(issue => issue.Code).ShouldBe(withheld
            ? [FhirConnectIssueCodes.FhirPath, FhirConnectIssueCodes.ResourceWithheld]
            : [FhirConnectIssueCodes.FhirPath]);
        _session.Issues.ShouldAllBe(issue => issue.MappingName == "label" && issue.Line == 11);
    }

    [Theory]
    [InlineData("", "meta.unknown", true, FhirConnectIssueCodes.FhirSchema)]
    [InlineData("", "meta.tag.unknown", true, FhirConnectIssueCodes.FhirSchema)]
    [InlineData("meta", "unknown", true, FhirConnectIssueCodes.FhirSchema)]
    [InlineData("", "meta.tag[0]", true, FhirConnectIssueCodes.FhirPath)]
    [InlineData("", "$resource.meta.tag", true, FhirConnectIssueCodes.FhirPath)]
    [InlineData("", "$fhirRoot.meta.tag", true, FhirConnectIssueCodes.FhirPath)]
    [InlineData("", "#bad.meta.tag", true, FhirConnectIssueCodes.FhirPath)]
    [InlineData("", "`meta`.tag", true, FhirConnectIssueCodes.FhirPath)]
    [InlineData("", "(meta).tag", true, FhirConnectIssueCodes.FhirPath)]
    [InlineData("", "$resource.metadata.tag", false, FhirConnectIssueCodes.FhirPath)]
    [InlineData("", "where(meta='x')", false, FhirConnectIssueCodes.FhirPath)]
    [InlineData("", "code.unknown", false, FhirConnectIssueCodes.FhirSchema)]
    [InlineData("", "code.where(text='anything.meta')[0]", false, FhirConnectIssueCodes.FhirPath)]
    [InlineData("code", "meta.unknown", false, FhirConnectIssueCodes.FhirSchema)]
    [InlineData("code", "$resource./* before */\"meta\".tag", true, FhirConnectIssueCodes.FhirPath)]
    public void GivenARefusedTarget_WhenResolving_ThenOnlyPossibleResourceMetaWithholdsTheOwner(
        string parent, string path, bool withheld, string refusal)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var start = parent.Length == 0 ? writer.Root : writer.Resolve(writer.Root, parent, false, LabelOrigin).ShouldNotBeNull();

        writer.Resolve(start, path, false, LabelOrigin).ShouldBeNull();

        _session.Issues.Select(issue => issue.Code).ShouldBe(withheld
            ? [refusal, FhirConnectIssueCodes.ResourceWithheld]
            : [refusal]);
        _session.Issues.ShouldAllBe(issue => issue.MappingName == "label" && issue.Line == 11);
        (writer.Build() is null).ShouldBe(withheld);
    }

    [Theory]
    [InlineData("/* before */ meta.tag", true, 0)]
    [InlineData("/* one *//* two */meta.tag", true, 0)]
    [InlineData("// before .code\n\"meta\".tag", true, 0)]
    [InlineData("/* before */ `meta`.tag#bad", true, 0)]
    [InlineData("$resource./* before */meta.tag", true, 0)]
    [InlineData("$ resource.meta.tag", true, 0)]
    [InlineData("$/* gap */fhirRoot.meta.tag", true, 0)]
    [InlineData("$ /* gap */ resourceful.meta.tag", false, 0)]
    [InlineData("$ /* gap */ (resource).meta.tag", false, 0)]
    [InlineData("/* $ resource.meta.tag */code.unknown", false, 0)]
    [InlineData("'$ /* gap */ resource.meta.tag'.code", false, 0)]
    [InlineData("%resource./* before */meta.tag", true, 0)]
    [InlineData("/* before */ $fhirRoot.\"meta\".tag#bad", true, 0)]
    [InlineData("#bad./* before */\"meta\".tag", true, 0)]
    [InlineData("/* mention .meta */code.unknown", false, 0)]
    [InlineData("// mention .meta\ncode.unknown", false, 0)]
    [InlineData("/* before */code.meta.unknown", false, 0)]
    [InlineData("where(code.meta='x')", false, 0)]
    [InlineData("meta /* gap */ (code.meta = 'x').code", false, 4)]
    [InlineData("where(code.where(text='x').meta='y')", false, 16)]
    [InlineData("where(code.meta='x').meta.tag", true, 0)]
    [InlineData("where(code.meta='x'", false, 19)]
    [InlineData("'.meta'.code", false, 0)]
    [InlineData("\"code.meta\".unknown", false, 0)]
    [InlineData("$resource./* mention .meta */code.unknown", false, 0)]
    public void GivenRefusedSyntax_WhenResolving_ThenOnlyResourceNavigationCanWithhold(
        string path, bool withheld, int position)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");

        writer.Resolve(writer.Root, path, false, LabelOrigin).ShouldBeNull();

        _session.Issues.Select(issue => issue.Code).ShouldBe(withheld
            ? [FhirConnectIssueCodes.FhirPath, FhirConnectIssueCodes.ResourceWithheld]
            : [FhirConnectIssueCodes.FhirPath]);
        _session.Issues[0].Message.ShouldEndWith($"at position {position}");
        _session.Issues.ShouldAllBe(issue => issue.FhirPath == "Observation." + path && issue.MappingName == "label" && issue.Line == 11);
        var result = writer.Build();
        if (withheld)
        {
            result.ShouldBeNull();
        }
        else
        {
            result.ShouldNotBeNull()["status"]!.GetValue<string>().ShouldBe("final");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenALabelNestedPastTheDepthBound_WhenWritten_ThenItIsRefusedAndTheBundleStillBuilds(bool alongPath)
    {
        const int Levels = 501;
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Patient","active":true}""")!.AsObject(), WriterSession.Origin);
        var writer = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, writer.Root, "status", "final");
        var specimen = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(_session.Resolve(writer, writer.Root, "specimen"), specimen).ShouldBeTrue();
        _session.Write(writer, specimen.Root, "status", "available");
        var label = writer.Resolve(specimen.Root, "meta.security", true, LabelOrigin).ShouldNotBeNull();
        writer.SetPrimitive(writer.Resolve(label, "code", false, LabelOrigin).ShouldNotBeNull(), "R").ShouldBeTrue();

        if (alongPath)
        {
            var path = string.Concat(Enumerable.Repeat("extension.", Levels)) + "value.ofType(string)";
            writer.Resolve(label, path, false, LabelOrigin).ShouldBeNull();
        }
        else
        {
            var extension = new JsonObject { ["url"] = "urn:test:leaf", ["valueString"] = "sample leaf" };
            for (var level = 1; level < Levels; level++)
            {
                extension = new JsonObject { ["url"] = "urn:test:level", ["extension"] = new JsonArray(extension) };
            }

            writer.SetValue(label, "Coding", new JsonObject { ["code"] = "R", ["extension"] = new JsonArray(extension) }, null).ShouldBeFalse();
        }

        // Refused before anything deeper than the bound is written: nothing later needs to serialize it, and the
        // labelled owner is withheld while the unrelated entry is still published.
        var entries = bundle.Build()["entry"].ShouldNotBeNull().AsArray();
        entries.Select(entry => (string?)entry!["resource"]!["resourceType"]).ShouldBe(["Patient"]);
        var refusal = _session.Issues.Single(issue => issue.Code == FhirConnectIssueCodes.FhirDepthLimit);
        (refusal.MappingName, refusal.Line).ShouldBe(("label", 11));
        _session.Issues.ShouldAllBe(issue => !issue.Message.Contains("sample leaf") && !issue.Message.Contains("urn:test"));
        _session.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(1);
    }

    [Theory]
    [InlineData(29, true)]
    [InlineData(30, false)]
    public void GivenAValueAtTheDepthBound_WhenWrittenInAContainedResourceOfABundleEntry_ThenOnlyAValuePastItIsRefused(int extensionLevels, bool accepted)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var writer = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, writer.Root, "status", "final");
        var specimen = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(_session.Resolve(writer, writer.Root, "specimen"), specimen).ShouldBeTrue();
        _session.Write(writer, specimen.Root, "status", "available");
        var extension = new JsonObject { ["url"] = "urn:test:leaf", ["valueString"] = "sample leaf" };
        for (var level = 1; level < extensionLevels; level++)
        {
            extension = new JsonObject { ["url"] = "urn:test:level", ["extension"] = new JsonArray(extension) };
        }

        // The contained root object is the 6th container, its value adds two per extension level: 29 levels open the
        // 64th container, 30 would open the 66th. The bound still serializes in the worst case.
        writer.SetValue(specimen.Root, "Specimen", new JsonObject { ["extension"] = new JsonArray(extension) }, null).ShouldBe(accepted);

        var json = FhirJson.ToJson(bundle.Build());
        json.Contains("sample leaf", StringComparison.Ordinal).ShouldBe(accepted);
        _session.Issues.Select(issue => issue.Code).ShouldBe(accepted ? [] : [FhirConnectIssueCodes.FhirDepthLimit]);
    }

    [Theory]
    [InlineData(null, "meta.where(security.code='R')", false)]
    [InlineData("meta.where(security.code='R')", "", false)]
    [InlineData(null, "meta", true)]
    public void GivenALabelWrittenFirst_WhenAnEmptyMetaIsWrittenThroughALaterSecuritySelector_ThenItIsRefused(string? parent, string path, bool accepted)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        _session.Write(writer, writer.Root, "meta.security.code", "R");
        var start = parent is null ? writer.Root : writer.Resolve(writer.Root, parent, false, LabelOrigin).ShouldNotBeNull();

        // The selector finds the populated Meta it would otherwise have created; the handle keeps its write intent.
        var target = writer.Resolve(start, path, false, LabelOrigin).ShouldNotBeNull();
        writer.SetValue(target, "Meta", new JsonObject(), null).ShouldBe(accepted);

        (writer.Build() is null).ShouldBe(!accepted);
        _session.Issues.Select(issue => issue.Code).ShouldBe(accepted ? [] : [FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
    }

    [Theory]
    [InlineData("meta.where(security.code='R')", "", "Meta", """{"versionId":"not an id"}""")]
    [InlineData("meta.where(security.code='R')", "", "Meta", """{"security":[{"code":17}]}""")]
    [InlineData("meta.where(security.code='R')", "versionId", null, "not an id")]
    [InlineData("meta.where(security.code='R')", "tag", "Coding", """{"code":17}""")]
    public void GivenALabelWrittenFirst_WhenAnInvalidValueIsWrittenThroughALaterSecuritySelector_ThenTheOwnerIsWithheld(string selector, string below, string? fhirType, string value)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        _session.Write(writer, writer.Root, "meta.security.code", "R");
        var handle = writer.Resolve(writer.Root, selector, false, LabelOrigin).ShouldNotBeNull();
        var target = writer.Resolve(handle, below, false, LabelOrigin).ShouldNotBeNull();

        // As if the selector had created the Meta: any refused write through it is a failed label write.
        (fhirType is null ? writer.SetPrimitive(target, value) : writer.SetValue(target, fhirType, JsonNode.Parse(value)!, null)).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        var withheld = _session.Issues.Single(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld);
        (withheld.MappingName, withheld.Line, withheld.FhirPath).ShouldBe(("label", 11, target.ToString()));
        _session.Issues.ShouldAllBe(issue => !issue.Message.Contains("not an id"));
    }

    [Fact]
    public void GivenALabelWrittenFirst_WhenAPathBelowALaterSecuritySelectorIsRefused_ThenTheOwnerIsWithheld()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        _session.Write(writer, writer.Root, "meta.security.code", "R");
        var handle = writer.Resolve(writer.Root, "meta.where(security.code='R')", false, LabelOrigin).ShouldNotBeNull();

        writer.Resolve(handle, "unknown", false, LabelOrigin).ShouldBeNull();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
    }

    [Theory]
    [InlineData("meta", "", "Meta", """{"versionId":"not an id"}""")]
    [InlineData("meta", "versionId", null, "not an id")]
    public void GivenALabelWrittenFirst_WhenAnInvalidValueIsWrittenThroughAPlainMeta_ThenOnlyTheWriteIsRefused(string selector, string below, string? fhirType, string value)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        _session.Write(writer, writer.Root, "meta.security.code", "R");
        var target = writer.Resolve(writer.Resolve(writer.Root, selector, false, LabelOrigin).ShouldNotBeNull(), below, false, LabelOrigin).ShouldNotBeNull();

        (fhirType is null ? writer.SetPrimitive(target, value) : writer.SetValue(target, fhirType, JsonNode.Parse(value)!, null)).ShouldBeFalse();

        writer.Build().ShouldNotBeNull()["meta"]!["security"].ShouldBeJson("""[{"code":"R"}]""");
        _session.Issues.ShouldHaveSingleItem().Code.ShouldNotBe(FhirConnectIssueCodes.ResourceWithheld);
    }

    [Fact]
    public void GivenAWrittenLabel_WhenTheSameCodingIsWrittenAgain_ThenTheRepeatSucceeds()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var label = writer.Resolve(writer.Root, "meta.security", false, LabelOrigin).ShouldNotBeNull();
        writer.SetValue(label, "Coding", JsonNode.Parse("""{"code":"R"}""")!, null).ShouldBeTrue();
        writer.SetValue(label, "Coding", JsonNode.Parse("""{"code":"R"}""")!, null).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","meta":{"security":[{"code":"R"}]},"status":"final"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"contained":[{"resourceType":"Patient","meta":{"security":[{"code":"R"}]}}]}""", false)]
    [InlineData("""{"contained":[{"resourceType":"Patient","active":true},{"resourceType":"Patient","meta":null}]}""", false)]
    [InlineData("""{"contained":[{"resourceType":"Patient","contained":[{"resourceType":"Patient","meta":{"security":[]}}]}]}""", false)]
    [InlineData("""{"contained":[{"resourceType":"Patient","meta":{"security":[{"code":"R"}]}}]}""", true)]
    public void GivenARefusedResourcePayload_WhenAContainedResourceInItMayCarryALabel_ThenTheOwnerIsWithheld(string payload, bool atContainedRoot)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var target = writer.Root;
        var type = "Observation";
        if (atContainedRoot)
        {
            var specimen = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
            writer.SetReference(_session.Resolve(writer, writer.Root, "specimen"), specimen).ShouldBeTrue();
            _session.Write(writer, specimen.Root, "status", "available");
            (target, type) = (writer.Resolve(specimen.Root, string.Empty, false, LabelOrigin).ShouldNotBeNull(), "Specimen");
        }
        else
        {
            target = writer.Resolve(writer.Root, string.Empty, false, LabelOrigin).ShouldNotBeNull();
        }

        // F55 F-k: a value cannot carry resources, so the payload is refused. A contained resource's label would have
        // been lifted to the owner, which therefore must not ship the data written before without it.
        writer.SetValue(target, type, JsonNode.Parse(payload)!, null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
        _session.Issues[1].ShouldSatisfyAllConditions(
            issue => issue.MappingName.ShouldBe("label"),
            issue => issue.Line.ShouldBe(11),
            issue => issue.Message.ShouldNotContain("\"R\""));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(9, true)]
    public void GivenARefusedPayloadNestingUnlabelledContainedResources_WhenRefused_ThenOnlyNestingPastTheBoundWithholdsTheOwner(int levels, bool withheld)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var payload = new JsonObject { ["resourceType"] = "Patient", ["active"] = true };
        for (var level = 0; level < levels; level++)
        {
            payload = new JsonObject { ["resourceType"] = "Patient", ["contained"] = new JsonArray(payload) };
        }

        payload.Remove("resourceType");
        writer.SetValue(writer.Root, "Observation", payload, null).ShouldBeFalse();

        (writer.Build() is null).ShouldBe(withheld);
        _session.Issues.Any(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(withheld);
    }

    [Theory]
    [InlineData(256, false)]
    [InlineData(257, true)]
    public void GivenARefusedPayloadWithManyUnlabelledContainedResources_WhenRefused_ThenOnlyAnInspectionPastTheBudgetWithholdsTheOwner(int count, bool withheld)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var contained = new JsonArray();
        for (var i = 0; i < count; i++)
        {
            contained.Add(new JsonObject { ["resourceType"] = "Patient", ["active"] = true });
        }

        writer.SetValue(writer.Root, "Observation", new JsonObject { ["contained"] = contained }, null).ShouldBeFalse();

        (writer.Build() is null).ShouldBe(withheld);
        _session.Issues.Any(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(withheld);
    }

    [Theory]
    [InlineData(256, false, false)]
    [InlineData(257, true, false)]
    [InlineData(257, true, true)]
    public void GivenARefusedPayloadWithManyMalformedContainedSlots_WhenRefused_ThenEverySlotIsChargedToTheBudget(int count, bool withheld, bool parsed)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var payload = parsed
            ? JsonNode.Parse("{\"contained\":[" + string.Join(",", Enumerable.Repeat("1", count)) + "]}")!.AsObject()
            : new JsonObject { ["contained"] = new JsonArray([.. Enumerable.Range(0, count).Select(_ => (JsonNode?)JsonValue.Create("x"))]) };

        writer.SetValue(writer.Root, "Observation", payload, null).ShouldBeFalse();

        (writer.Build() is null).ShouldBe(withheld);
        _session.Issues.Any(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(withheld);
    }

    [Theory]
    [InlineData("Observation", """{"contained":[{"resourceType":"Patient","active":true}]}""", "fhir-schema")]
    [InlineData("Observation", """{"extension":[{"url":"urn:test","valueMeta":{"security":[{"code":"R"}]}}],"status":"amended"}""", "fhir-conflict")]
    [InlineData("Parameters", """{"parameter":[{"name":"p","resource":{"resourceType":"Patient","meta":{"security":[{"code":"R"}]}}}]}""", "fhir-schema")]
    public void GivenARefusedResourcePayload_WhenNoLabelInItAppliesToTheOwner_ThenOnlyTheWriteIsRefused(string resourceType, string payload, string code)
    {
        var writer = _session.Create(resourceType);
        var field = resourceType == "Parameters" ? "id" : "status";
        _session.Write(writer, writer.Root, field, "final");

        // A Meta inside a datatype extension is not resource metadata, and an embedded resource's label protects only
        // that resource, which is not written.
        writer.SetValue(writer.Root, resourceType, JsonNode.Parse(payload)!, null).ShouldBeFalse();

        ((string?)writer.Build().ShouldNotBeNull()[field]).ShouldBe("final");
        _session.SingleIssue().Code.ShouldBe(code);
    }
}
