// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Contained resources: empty ones are stripped with their references, then local ids "1".."n" follow openFHIR's
/// populated-reference traversal (ToFhirPrePostProcessor.stripEmptyContained): depth-first in output order, entering
/// each referenced resource at its first reference.
/// </summary>
public class FhirTargetWriterContainedTests
{
    [Fact]
    public void GivenARefusedExtensionValueMeta_WhenItsPayloadContainsSecurity_ThenTheOwnerIsNotWithheld()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var meta = _session.Resolve(writer, writer.Root, "extension.value.ofType(Meta)");
        _session.Write(writer, meta, "tag.code", "existing");
        writer.SetValue(meta, "Meta", JsonNode.Parse("""{"security":[{"code":"R"}],"tag":[{"code":"different"}]}""")!, null).ShouldBeFalse();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","extension":[{"valueMeta":{"tag":[{"code":"existing"}]}}],"status":"final"}
            """);
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
    }

    [Fact]
    public void GivenAThrowingWholeResourceLabelWrite_WhenTheCallerBuildsAfterRollback_ThenNoClinicalEntryCanBeAdded()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var payload = JsonNode.Parse("""{"meta":{"security":[{"code":"R"}]}}""")!;
        writer.Journal.BeforeRecord = () => throw new InvalidOperationException("injected");
        Should.Throw<InvalidOperationException>(() => writer.SetValue(writer.Root, "Observation", payload, null));
        writer.Journal.BeforeRecord = null;
        writer.SetValue(writer.Root, "Observation", payload, null).ShouldBeTrue();

        writer.Build().ShouldBeNull();
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.ResourceWithheld);
    }

    [Theory]
    [InlineData("meta")]
    [InlineData("root")]
    [InlineData("coding")]
    [InlineData("primitive")]
    public void GivenARefusedSecurityWrite_WhenBuildingTheBundle_ThenTheOwnerAndItsContainedDataAreWithheld(string write)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var writer = bundle.AddInlineEntry("DiagnosticReport", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, writer.Root, "status", "final");
        var child = Contained(writer, "Observation");
        _session.Write(writer, child.Root, "status", "final");
        _session.Write(writer, child.Root, "meta.tag.code", "existing");
        for (var i = 0; i < 2; i++)
        {
            var reference = _session.Resolve(writer, writer.Root, "result", createNew: true);
            _session.Write(writer, reference, "display", "private display");
            writer.SetReference(reference, child).ShouldBeTrue();
        }

        var origin = new FhirWriteOrigin("label mapping", new Model.SourceLocation("labels.yml", 7, 3), "label", "/source");
        var path = write switch { "root" => "", "meta" => "meta", "coding" => "meta.security", _ => "meta.security.code" };
        var target = writer.Resolve(child.Root, path, false, origin).ShouldNotBeNull();
        var meta = JsonNode.Parse("""{"security":[{"code":"R"}],"tag":[{"code":"different"}]}""")!;
        var success = write switch
        {
            "root" => writer.SetValue(target, "Observation", new JsonObject { ["meta"] = meta }, null),
            "meta" => writer.SetValue(target, "Meta", meta, null),
            "coding" => writer.SetValue(target, "Coding", JsonNode.Parse("""{"code":17}""")!, null),
            _ => writer.SetPrimitive(target, "invalid  code"),
        };
        success.ShouldBeFalse();
        _session.Write(writer, child.Root, "code.text", "later clinical write");
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Patient","active":true}""")!.AsObject(), WriterSession.Origin);

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","active":true}}]}
            """);
        var issue = _session.Issues.Single(i => i.Code == "resource-withheld");
        (issue.MappingName, issue.OpenEhrPath, issue.File, issue.Line, issue.Column, issue.FhirPath).ShouldBe(
            ("label", "/source", "labels.yml", 7, 3, target.Path));
        issue.Message.ShouldBe("label mapping: security label could not be written; resource withheld");
    }

    [Fact]
    public void GivenARestrictedContainedObservation_WhenBuilding_ThenTheOwnerCarriesItsConfidentialityLabel()
    {
        var writer = _session.Create("DiagnosticReport");
        var observation = Contained(writer, "Observation");
        Reference(writer, writer.Root, "result", observation);
        _session.Write(writer, observation.Root, "status", "final");
        var origin = new FhirWriteOrigin("label mapping", new Model.SourceLocation("labels.yml", 7, 3), "label", "/source");
        SecurityLabel(writer, observation.Root, """
            {"display":"Restricted","code":"R","system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality"}
            """, origin);

        writer.Build().ShouldBeJson("""
            {"resourceType":"DiagnosticReport","meta":{"security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R","display":"Restricted"}]},
             "contained":[{"resourceType":"Observation","id":"1","status":"final"}],"result":[{"reference":"#1"}]}
            """);
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column, issue.MappingName, issue.OpenEhrPath).ShouldBe(
            (FhirConnectIssueCodes.FhirSchema, "Observation.meta.security", "labels.yml", 7, 3, "label", "/source"));
        issue.Message.ShouldBe("label mapping: the contained meta.security label was moved to the container's meta.security");
    }

    [Theory]
    [InlineData("""{"system":"urn:first","code":"R","display":"Owner spelling"}""", false)]
    [InlineData("""{"system":"urn:first","code":"R","display":"Child spelling"}""", true)]
    [InlineData("""{"system":"urn:first","version":"2","code":"R","display":"Owner spelling"}""", true)]
    [InlineData("""{"extension":[{"url":"urn:test:detail","valueString":"sample detail"}],"system":"urn:first","code":"R","display":"Owner spelling"}""", true)]
    [InlineData("""{"system":"urn:first","code":"R","display":"Owner spelling","_display":{"id":"spelling"}}""", true)]
    [InlineData("""{"system":"urn:first","code":"R","display":"Owner spelling","userSelected":true}""", true)]
    public void GivenALiftedCodingWithTheOwnersSecurityKey_WhenBuilding_ThenOnlyAnEntirelyEqualCodingIsCoalesced(string child, bool kept)
    {
        const string Owner = """{"system":"urn:first","code":"R","display":"Owner spelling"}""";
        var writer = _session.Create("DiagnosticReport");
        var observation = Contained(writer, "Observation");
        Reference(writer, writer.Root, "result", observation);
        _session.Write(writer, observation.Root, "status", "final");
        SecurityLabel(writer, writer.Root, Owner);
        SecurityLabel(writer, observation.Root, child);
        SecurityLabel(writer, observation.Root, """{"system":"urn:second","code":"R"}""");

        // F51 F-a: (system, code) does not identify a Coding. A lifted Coding that differs in any detail is kept whole
        // beside the owner's, never truncated to it; only an entirely equal one is not repeated.
        writer.Build().ShouldNotBeNull()["meta"]!["security"]!.ShouldBeJson(
            "[" + Owner + (kept ? "," + child : "") + """,{"system":"urn:second","code":"R"}]""");
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.FhirSchema]);
    }

    [Fact]
    public void GivenLiftedCodingsLinkingAContainedResource_WhenBuilding_ThenTheyAreNotCoalescedByAPlaceholder()
    {
        var writer = _session.Create("DiagnosticReport");
        var observation = Contained(writer, "Observation");
        Reference(writer, writer.Root, "result", observation);
        _session.Write(writer, observation.Root, "status", "final");
        foreach (var root in new[] { writer.Root, observation.Root })
        {
            var coding = _session.Resolve(writer, root, "meta.security", createNew: true);
            _session.Write(writer, coding, "code", "R");
            writer.SetReference(_session.Resolve(writer, coding, "extension.where(url='urn:test:source').value.ofType(Reference)"), observation).ShouldBeTrue();
        }

        const string Linked = """{"extension":[{"url":"urn:test:source","valueReference":{"reference":"#1"}}],"code":"R"}""";
        writer.Build().ShouldNotBeNull()["meta"]!["security"]!.ShouldBeJson("[" + Linked + "," + Linked + "]");
    }

    [Fact]
    public void GivenManyLiftedLabelsWithDistinctCodes_WhenBuilding_ThenCoalescingStaysLinear()
    {
        const int Labels = 2000;
        var writer = _session.Create("DiagnosticReport");
        var observation = Contained(writer, "Observation");
        Reference(writer, writer.Root, "result", observation);
        _session.Write(writer, observation.Root, "status", "final");
        for (var i = 0; i < Labels; i++)
        {
            SecurityLabel(writer, observation.Root, $$"""{"system":"urn:labels","code":"c{{i}}","display":"label {{i}}"}""");
        }

        // Every label once more, entirely equal: each is coalesced with its first copy, not kept twice.
        for (var i = 0; i < Labels; i++)
        {
            SecurityLabel(writer, observation.Root, $$"""{"system":"urn:labels","code":"c{{i}}","display":"label {{i}}"}""");
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var resource = writer.Build().ShouldNotBeNull();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        resource["meta"]!["security"]!.AsArray().Count.ShouldBe(Labels);

        // Linear coalescing allocates about 120 MB here; comparing each label with every kept one allocated about 94 GB.
        allocated.ShouldBeLessThan(512L * 1024 * 1024);
    }

    [Fact]
    public void GivenALiftedDisplaySerializingLikeTheOwners_WhenItIsIllFormed_ThenItIsRefusedAtTheWriteNotCoalesced()
    {
        var writer = _session.Create("DiagnosticReport");
        var observation = Contained(writer, "Observation");
        Reference(writer, writer.Root, "result", observation);
        _session.Write(writer, observation.Root, "status", "final");
        SecurityLabel(writer, writer.Root, "{\"code\":\"R\",\"display\":\"a\uFFFD\"}");
        var origin = new FhirWriteOrigin("label mapping", new Model.SourceLocation("labels.yml", 7, 3), "label", "/source");
        var target = writer.Resolve(observation.Root, "meta.security", true, origin).ShouldNotBeNull();

        // A lone surrogate and U+FFFD serialize alike; the ill-formed text never reaches the lift's comparison.
        writer.SetValue(target, "Coding", new JsonObject { ["code"] = "R", ["display"] = "a\uD800" }, null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => (issue.Code, issue.MappingName)).ShouldBe(
            [(FhirConnectIssueCodes.FhirSchema, "label"), (FhirConnectIssueCodes.ResourceWithheld, "label")]);
        _session.Issues[1].FhirPath.ShouldBe("Observation.meta.security");
    }

    [Fact]
    public void GivenDifferentLabelsOnNestedContainedResources_WhenBuilding_ThenBothReachTheTopLevelOwnerInCreationOrder()
    {
        var writer = _session.Create("DiagnosticReport");
        var specimen = Contained(writer, "Specimen");
        var observation = Contained(writer, "Observation");
        Reference(writer, writer.Root, "result", observation);
        Reference(writer, observation.Root, "specimen", specimen);
        _session.Write(writer, observation.Root, "status", "final");
        _session.Write(writer, specimen.Root, "status", "available");
        SecurityLabel(writer, observation.Root, """{"system":"urn:labels","code":"R"}""");
        SecurityLabel(writer, specimen.Root, """{"system":"urn:labels","code":"V"}""");

        writer.Build().ShouldBeJson("""
            {"resourceType":"DiagnosticReport","meta":{"security":[{"system":"urn:labels","code":"V"},{"system":"urn:labels","code":"R"}]},
             "contained":[{"resourceType":"Observation","id":"1","status":"final","specimen":{"reference":"#2"}},
                          {"resourceType":"Specimen","id":"2","status":"available"}],"result":[{"reference":"#1"}]}
            """);
        _session.Issues.Select(issue => issue.FhirPath).ShouldBe(["Specimen.meta.security", "Observation.meta.security"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenForbiddenContainedMeta_WhenBuilding_ThenOnlyPermittedContentCountsAndEachOmissionIsPositioned(bool keepTag)
    {
        var writer = _session.Create("DiagnosticReport");
        var child = Contained(writer, "Observation");
        Reference(writer, writer.Root, "result", child);
        _session.Write(writer, writer.Root, "meta.versionId", "owner-version");
        var origin = new FhirWriteOrigin("meta write", new Model.SourceLocation("meta.yml", 7, 3), "meta", "/source");
        var meta = writer.Resolve(child.Root, "meta", false, origin).ShouldNotBeNull();
        var imported = JsonNode.Parse("""
            {"_versionId":{"id":"marker"},"lastUpdated":"2024-01-01T10:00:00Z","security":[{"code":"restricted"}]}
            """)!.AsObject();
        if (keepTag)
        {
            imported["tag"] = JsonNode.Parse("""[{"code":"keep"}]""");
        }

        writer.SetValue(meta, "Meta", imported, null).ShouldBeTrue();

        writer.Build().ShouldBeJson(keepTag ? """
            {"resourceType":"DiagnosticReport","meta":{"versionId":"owner-version","security":[{"code":"restricted"}]},
             "contained":[{"resourceType":"Observation","id":"1","meta":{"tag":[{"code":"keep"}]}}],"result":[{"reference":"#1"}]}
            """ : """{"resourceType":"DiagnosticReport","meta":{"versionId":"owner-version","security":[{"code":"restricted"}]}}""");
        _session.Issues.Select(issue => issue.FhirPath).ShouldBe(["Observation.meta.versionId", "Observation.meta.lastUpdated", "Observation.meta.security"]);
        _session.Issues.ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.FhirSchema && issue.MappingName == "meta"
            && issue.File == "meta.yml" && issue.Line == 7 && issue.Column == 3 && issue.OpenEhrPath == "/source");
    }

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("Binary")]
    [InlineData("Bundle")]
    public void GivenAnOwnerWithoutContained_WhenCreatingAContainedPatient_ThenCreationIsRefused(string owner)
    {
        var writer = _session.Create(owner);

        writer.CreateContained("Patient", WriterSession.Origin).ShouldBeNull();

        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirSchema, owner + ".contained"));
        writer.Build().ShouldBeJson($$"""{"resourceType":"{{owner}}"}""");
        _session.Issues.Count.ShouldBe(1);
    }

    [Fact]
    public void GivenLabReportGraphWithAnEmptyContained_WhenBuilding_ThenIdsFollowTheKdsGoldenPatternAndTheEmptyOneIsStripped()
    {
        var writer = _session.Create("DiagnosticReport");

        // Created in an order unlike the expected numbering, to show creation order does not decide the ids.
        var analyte2 = Contained(writer, "Observation");
        var analyte2Specimen = Contained(writer, "Specimen");
        var analyte1 = Contained(writer, "Observation");
        var analyte1Specimen = Contained(writer, "Specimen");
        var reportSpecimen = Contained(writer, "Specimen");
        var encounter = Contained(writer, "Encounter");
        var empty = Contained(writer, "Practitioner");

        _session.Write(writer, writer.Root, "status", "final");
        Reference(writer, writer.Root, "performer", empty);
        Reference(writer, writer.Root, "result", analyte1);
        Reference(writer, writer.Root, "result", analyte2);
        Reference(writer, writer.Root, "specimen", reportSpecimen);
        Reference(writer, writer.Root, "encounter", encounter);
        _session.Write(writer, encounter.Root, "identifier.value", "MII_0000001");
        _session.Write(writer, reportSpecimen.Root, "identifier.value", "BP_000001");
        Analyte(writer, analyte1, "26464-8", analyte1Specimen, "S1");
        Analyte(writer, analyte2, "718-7", analyte2Specimen, "S2");

        writer.Build().ShouldBeJson("""
            {"resourceType":"DiagnosticReport",
             "contained":[
               {"resourceType":"Encounter","id":"1","identifier":[{"value":"MII_0000001"}]},
               {"resourceType":"Specimen","id":"2","identifier":[{"value":"BP_000001"}]},
               {"resourceType":"Observation","id":"3","status":"final","code":{"coding":[{"code":"26464-8"}]},"specimen":{"reference":"#4"}},
               {"resourceType":"Specimen","id":"4","identifier":[{"value":"S1"}]},
               {"resourceType":"Observation","id":"5","status":"final","code":{"coding":[{"code":"718-7"}]},"specimen":{"reference":"#6"}},
               {"resourceType":"Specimen","id":"6","identifier":[{"value":"S2"}]}],
             "status":"final",
             "encounter":{"reference":"#1"},
             "specimen":[{"reference":"#2"}],
             "result":[{"reference":"#3"},{"reference":"#5"}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenReferenceWithOtherContent_WhenItsContainedIsEmpty_ThenOnlyTheReferenceStringIsStripped()
    {
        var writer = _session.Create("Observation");
        var empty = Contained(writer, "Specimen");
        var specimen = _session.Resolve(writer, writer.Root, "specimen");
        writer.SetReference(specimen, empty).ShouldBeTrue();
        _session.Write(writer, specimen, "display", "venous blood");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","specimen":{"display":"venous blood"}}""");
    }

    [Fact]
    public void GivenContainedWhoseOnlyContentIsAReferenceToAnEmptyContained_WhenBuilding_ThenBothAreStripped()
    {
        var writer = _session.Create("DiagnosticReport");
        var observation = Contained(writer, "Observation");
        var specimen = Contained(writer, "Specimen");
        writer.SetReference(_session.Resolve(writer, observation.Root, "specimen"), specimen).ShouldBeTrue();
        Reference(writer, writer.Root, "result", observation);
        _session.Write(writer, writer.Root, "status", "final");

        writer.Build().ShouldBeJson("""{"resourceType":"DiagnosticReport","status":"final"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenContainedReferencedTwice_WhenBuilding_ThenTheFirstReferenceNumbersItAndBothShareTheId()
    {
        var writer = _session.Create("DiagnosticReport");
        var observation = Contained(writer, "Observation");
        var specimen = Contained(writer, "Specimen");
        _session.Write(writer, specimen.Root, "identifier.value", "S1");
        _session.Write(writer, observation.Root, "status", "final");
        writer.SetReference(_session.Resolve(writer, observation.Root, "specimen"), specimen).ShouldBeTrue();
        Reference(writer, writer.Root, "specimen", specimen);
        Reference(writer, writer.Root, "result", observation);

        writer.Build().ShouldBeJson("""
            {"resourceType":"DiagnosticReport",
             "contained":[
               {"resourceType":"Specimen","id":"1","identifier":[{"value":"S1"}]},
               {"resourceType":"Observation","id":"2","status":"final","specimen":{"reference":"#1"}}],
             "specimen":[{"reference":"#1"}],
             "result":[{"reference":"#2"}]}
            """);
    }

    [Fact]
    public void GivenContainedReferencingEachOther_WhenBuilding_ThenTheCycleIsNumberedOnce()
    {
        var writer = _session.Create("Observation");
        var first = Contained(writer, "Observation");
        var second = Contained(writer, "Observation");
        _session.Write(writer, first.Root, "status", "final");
        _session.Write(writer, second.Root, "status", "final");
        Reference(writer, first.Root, "hasMember", second);
        Reference(writer, second.Root, "hasMember", first);
        Reference(writer, writer.Root, "hasMember", first);

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation",
             "contained":[
               {"resourceType":"Observation","id":"1","status":"final","hasMember":[{"reference":"#2"}]},
               {"resourceType":"Observation","id":"2","status":"final","hasMember":[{"reference":"#1"}]}],
             "hasMember":[{"reference":"#1"}]}
            """);
    }

    [Fact]
    public void GivenContainedWhoseOnlyContentIsReferencesToEachOther_WhenBuilding_ThenTheyCountAsEmpty()
    {
        var writer = _session.Create("Observation");
        var first = Contained(writer, "Observation");
        var second = Contained(writer, "Observation");
        Reference(writer, first.Root, "hasMember", second);
        Reference(writer, second.Root, "hasMember", first);
        Reference(writer, writer.Root, "hasMember", first);
        _session.Write(writer, writer.Root, "status", "final");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenPopulatedContainedThatIsNeverReferenced_WhenBuilding_ThenItIsLeftOutWithAnIssue()
    {
        var writer = _session.Create("Observation");
        var orphan = Contained(writer, "Specimen");
        _session.Write(writer, orphan.Root, "identifier.value", "S1");
        _session.Write(writer, writer.Root, "status", "final");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");

        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirSchema, "Specimen"));
        issue.Message.ShouldContain("never referenced");
    }

    [Fact]
    public void GivenContainedWithAWrittenId_WhenBuilding_ThenTheAssignedIdWinsWithAnIssue()
    {
        var writer = _session.Create("Observation");
        var specimen = Contained(writer, "Specimen");
        _session.Write(writer, specimen.Root, "id", "mine");
        _session.Write(writer, specimen.Root, "identifier.value", "S1");
        Reference(writer, writer.Root, "specimen", specimen);

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Specimen","id":"1","identifier":[{"value":"S1"}]}],"specimen":{"reference":"#1"}}
            """);
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
    }

    [Fact]
    public void GivenTargetThatIsNotAReference_WhenSettingAReference_ThenSchemaIssue()
    {
        var writer = _session.Create("Observation");
        var specimen = Contained(writer, "Specimen");

        writer.SetReference(_session.Resolve(writer, writer.Root, "code"), specimen).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Fact]
    public void GivenReferenceChoice_WhenSettingAReference_ThenTheReferenceBranchIsChosen()
    {
        var writer = _session.Create("Observation");
        var specimen = Contained(writer, "Specimen");
        _session.Write(writer, specimen.Root, "identifier.value", "S1");
        var focus = Contained(writer, "Patient");
        _session.Write(writer, focus.Root, "active", "true");

        writer.SetReference(_session.Resolve(writer, writer.Root, "extension.value"), specimen).ShouldBeTrue();
        _session.Write(writer, writer.Root, "extension.url", "http://example.org/specimen");
        Reference(writer, writer.Root, "focus", focus);

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation",
             "contained":[{"resourceType":"Specimen","id":"1","identifier":[{"value":"S1"}]},{"resourceType":"Patient","id":"2","active":true}],
             "extension":[{"url":"http://example.org/specimen","valueReference":{"reference":"#1"}}],
             "focus":[{"reference":"#2"}]}
            """);
    }

    [Fact]
    public void GivenReferenceAlreadySet_WhenSettingAnotherContained_ThenConflict()
    {
        var writer = _session.Create("Observation");
        var first = Contained(writer, "Specimen");
        var second = Contained(writer, "Specimen");
        var specimen = _session.Resolve(writer, writer.Root, "specimen");

        writer.SetReference(specimen, first).ShouldBeTrue();
        writer.SetReference(specimen, first).ShouldBeTrue();
        _session.Issues.ShouldBeEmpty();
        writer.SetReference(specimen, second).ShouldBeFalse();
        writer.SetPrimitive(_session.Resolve(writer, specimen, "reference"), "Specimen/1").ShouldBeFalse();

        _session.Issues.Count.ShouldBe(2);
        _session.Issues.ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.FhirConflict);
    }

    [Fact]
    public void GivenUnknownContainedType_WhenCreating_ThenSchemaIssueAndNoHandle()
    {
        var writer = _session.Create("Observation");

        writer.CreateContained("Foo", WriterSession.Origin).ShouldBeNull();

        (_session.SingleIssue().Severity, _session.SingleIssue().Code).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirSchema));
    }

    [Fact]
    public void GivenContainedOfAnotherWriter_WhenReferencing_ThenArgumentException()
    {
        var writer = _session.Create("Observation");
        var other = _session.Create("Observation");
        var foreign = Contained(other, "Specimen");

        Should.Throw<ArgumentException>(() => writer.SetReference(_session.Resolve(writer, writer.Root, "specimen"), foreign));
        Should.Throw<ArgumentNullException>(() => writer.SetReference(writer.Root, null!));
        Should.Throw<ArgumentNullException>(() => writer.CreateContained(null!, WriterSession.Origin));
        Should.Throw<ArgumentNullException>(() => writer.CreateContained("Specimen", null!));
    }

    private ContainedRef Contained(FhirTargetWriter writer, string resourceType) =>
        writer.CreateContained(resourceType, WriterSession.Origin).ShouldNotBeNull();

    private static void SecurityLabel(FhirTargetWriter writer, FhirWriteTarget root, string coding, FhirWriteOrigin? origin = null)
    {
        var target = writer.Resolve(root, "meta.security", createNewOccurrence: true, origin ?? WriterSession.Origin).ShouldNotBeNull();
        writer.SetValue(target, "Coding", JsonNode.Parse(coding)!, null).ShouldBeTrue();
    }

    private void Reference(FhirTargetWriter writer, FhirWriteTarget owner, string path, ContainedRef contained) =>
        writer.SetReference(_session.Resolve(writer, owner, path, createNew: true), contained).ShouldBeTrue();

    private void Analyte(FhirTargetWriter writer, ContainedRef observation, string loinc, ContainedRef specimen, string specimenId)
    {
        _session.Write(writer, observation.Root, "status", "final");
        _session.Write(writer, observation.Root, "code.coding.code", loinc);
        Reference(writer, observation.Root, "specimen", specimen);
        _session.Write(writer, specimen.Root, "identifier.value", specimenId);
    }
}
