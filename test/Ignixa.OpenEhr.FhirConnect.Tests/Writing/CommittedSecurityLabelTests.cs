// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class CommittedSecurityLabelTests
{
    private static readonly FhirWriteOrigin LabelOrigin = new("label mapping", new Model.SourceLocation("labels.yml", 17, 5), "label", "/source/label");
    private const string ReferenceLabel = """{"extension":[{"url":"urn:test:label","valueReference":{"reference":"#1"}}]}""";

    [Theory]
    [InlineData("component")]
    [InlineData("meta")]
    [InlineData("resource")]
    [InlineData("predicate")]
    public void GivenACommittedLabelAndAnUnrelatedRollback_WhenItsSourceIsDisplaced_ThenTheOriginalCommitmentStillWithholdsTheOwner(string write)
    {
        var session = new WriterSession();
        var writer = session.Create("Observation");
        session.Write(writer, writer.Root, "status", "final");
        var child = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        var subject = session.Resolve(writer, writer.Root, "subject");
        writer.SetReference(subject, child).ShouldBeTrue();
        const string Coding = """{"code":"R"}""";
        switch (write)
        {
            case "component":
                writer.SetPrimitive(writer.Resolve(child.Root, "meta.security.code", false, LabelOrigin).ShouldNotBeNull(), "R").ShouldBeTrue();
                break;
            case "meta":
                writer.SetValue(writer.Resolve(child.Root, "meta", false, LabelOrigin).ShouldNotBeNull(), "Meta", JsonNode.Parse("""{"security":[{"code":"R"}]}""")!, null).ShouldBeTrue();
                break;
            case "resource":
                writer.SetValue(writer.Resolve(child.Root, "", false, LabelOrigin).ShouldNotBeNull(), "Patient", JsonNode.Parse("""{"meta":{"security":[{"code":"R"}]}}""")!, null).ShouldBeTrue();
                break;
            default:
                writer.SetPrimitive(writer.Resolve(child.Root, "meta.where(security.code='R').versionId", false, LabelOrigin).ShouldNotBeNull(), "one").ShouldBeTrue();
                break;
        }

        // Stage an unrelated id on the owner and refuse the import at its conflicting status.
        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"id":"staged","status":"different"}""")!, null).ShouldBeFalse();
        writer.SetReference(subject, writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull(), replaceContent: true).ShouldBeTrue();
        writer.Build().ShouldBeNull();
        var issue = session.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
        (issue.MappingName, issue.File, issue.Line, issue.FhirPath).ShouldBe(("label", "labels.yml", 17, "Observation.meta.security"));
        issue.Message.ShouldNotContain(Coding);
    }

    [Fact]
    public void GivenContentCommittedInsideALabel_WhenReplacingItsReference_ThenTheOldContentCannotBeForgotten()
    {
        var session = new WriterSession();
        var writer = session.Create("Observation");
        session.Write(writer, writer.Root, "status", "final");
        Commit(writer, writer.Root, JsonNode.Parse("""{"code":"R","extension":[{"url":"urn:test","valueReference":{"display":"sample display"}}]}""")!.AsObject());
        var patient = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        session.Write(writer, patient.Root, "active", "true");
        writer.SetReference(session.Resolve(writer, writer.Root, "meta.security.extension.value.ofType(Reference)"), patient, replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeNull();
        session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.MappingName == "label");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenALabelTarget_WhenAReplacingLinkIsRefused_ThenTheOwnerIsWithheld(bool discarded)
    {
        // F51 F-d: a refused replacement under a label is a failed label write, whatever the label held before.
        var session = new WriterSession();
        var writer = session.Create("Observation");
        session.Write(writer, writer.Root, "status", "final");
        var patient = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        session.Write(writer, patient.Root, "active", "true");
        var label = writer.Resolve(writer.Root, "meta.security", false, LabelOrigin).ShouldNotBeNull();
        writer.SetPrimitive(writer.Resolve(label, "code", false, LabelOrigin).ShouldNotBeNull(), "R").ShouldBeTrue();
        var target = writer.Resolve(label, "code", false, LabelOrigin).ShouldNotBeNull();
        if (discarded)
        {
            // A handle below a Reference whose content an earlier replacement discarded reaches nothing that is emitted.
            var reference = writer.Resolve(label, "extension.value.ofType(Reference)", false, LabelOrigin).ShouldNotBeNull();
            target = writer.Resolve(reference, "display", false, LabelOrigin).ShouldNotBeNull();
            writer.SetPrimitive(target, "sample display").ShouldBeTrue();
            writer.SetReference(reference, patient, replaceContent: true).ShouldBeTrue();
        }

        writer.SetReference(target, patient, replaceContent: true).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        var withheld = session.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
        (withheld.MappingName, withheld.Line, withheld.FhirPath).ShouldBe(("label", 17, target.ToString()));
        withheld.Message.ShouldNotContain("sample display");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenACommittedExtensionOnlySecurityLabel_WhenItsReferenceIsPruned_ThenTheObservationCannotBeEmitted(bool live)
    {
        var session = new WriterSession();
        var writer = session.Create("Observation");
        session.Write(writer, writer.Root, "status", "final");
        var target = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        session.Write(writer, target.Root, "status", "final");
        var member = session.Resolve(writer, writer.Root, "hasMember");
        writer.SetReference(member, target).ShouldBeTrue();
        Commit(writer, writer.Root, JsonNode.Parse(ReferenceLabel)!.AsObject());
        if (!live)
        {
            // Displacement, not a failed label write: the final comparison must detect the lost Coding.
            writer.SetReference(member, writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull(), replaceContent: true).ShouldBeTrue();
        }

        var resource = writer.Build();
        if (live)
        {
            resource.ShouldNotBeNull()["meta"]!["security"].ShouldBeJson("[" + ReferenceLabel + "]");
        }
        else
        {
            resource.ShouldBeNull();
            var issue = session.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.MappingName == "label");
            (issue.File, issue.Line, issue.Column, issue.OpenEhrPath, issue.FhirPath).ShouldBe(("labels.yml", 17, 5, "/source/label", "Observation.meta.security"));
            issue.Message.ShouldNotContain("urn:test:label");
            issue.Message.ShouldNotContain("#1");
        }
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "The generated label commitments must be reproducible.")]
    public void GivenSeededCommittedLabels_WhenPublishingOwners_ThenEveryEmittedOwnerContainsEveryCommittedCoding()
    {
        var random = new Random(80317);
        for (var trial = 0; trial < 30; trial++)
        {
            var session = new WriterSession();
            var bundle = new FhirBundleBuilder(session.Issues);
            Dictionary<string, List<JsonObject>> committed = [];
            Dictionary<string, List<(string Target, JsonObject Reference)>> crossEntry = [];
            List<string> expectedOwners = [];
            for (var index = 0; index < 4; index++)
            {
                var id = $"owner-{index}";
                var writer = bundle.AddInlineEntry("Observation", WriterSession.Origin, id).ShouldNotBeNull();
                session.Write(writer, writer.Root, "status", "final");
                var edges = crossEntry[id] = [];
                for (var edge = 0; edge < 3; edge++)
                {
                    var targetId = $"owner-{random.Next(4)}";
                    var reference = new JsonObject { ["reference"] = "Observation/" + targetId, ["display"] = "sample-" + targetId };
                    writer.SetValue(session.Resolve(writer, writer.Root, "focus", createNew: true), "Reference", reference, null).ShouldBeTrue();
                    edges.Add((targetId, reference));
                }
                var target = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
                session.Write(writer, target.Root, "status", "final");
                var member = session.Resolve(writer, writer.Root, "hasMember");
                writer.SetReference(member, target).ShouldBeTrue();
                var live = index == 0 || (index > 1 && random.Next(2) == 0);
                var labels = committed[id] = [];
                var displaceLabelledSource = !live && (index == 1 || random.Next(2) == 0);
                var count = random.Next(2, 6);
                for (var n = 0; n < count; n++)
                {
                    // In the displacement case no committed Coding *references* the old target. The
                    // invariant must stand on its own when ordinary labels disappear with their source.
                    var label = n == 0 || displaceLabelledSource ? new JsonObject() : JsonNode.Parse(ReferenceLabel)!.AsObject();
                    if (n == 0 || displaceLabelledSource || random.Next(2) == 0)
                    {
                        label["code"] = $"test-{n}";
                    }

                    // A distinct child's label protects the top-level owner after dom-5 lifting.
                    var at = n == 0 && displaceLabelledSource ? target.Root : random.Next(2) == 0 ? writer.Root
                        : writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull().Root;
                    Commit(writer, at, label);
                    labels.Add((JsonObject)label.DeepClone());
                }

                if (live)
                {
                    expectedOwners.Add(id);
                }
                else if (!displaceLabelledSource && random.Next(2) == 0)
                {
                    writer.SetPrimitive(session.Resolve(writer, target.Root, "meta.security"), "refused").ShouldBeFalse();
                }
                else
                {
                    writer.SetReference(member, writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull(), replaceContent: true).ShouldBeTrue();
                }
            }

            var emitted = bundle.Build()["entry"]!.AsArray().Select(e => e!["resource"]!).ToDictionary(r => (string)r["id"]!);
            foreach (var (id, resource) in emitted)
            {
                var survivingEdges = crossEntry[id].Where(e => expectedOwners.Contains(e.Target)).Select(e => e.Reference).ToArray();
                JsonNode.DeepEquals(resource["focus"], survivingEdges.Length == 0 ? null : new JsonArray([.. survivingEdges])).ShouldBeTrue($"trial {trial}, owner {id}: cross-entry references");
                var actual = resource["meta"]?["security"].ShouldNotBeNull().AsArray().ToList() ?? [];
                foreach (var label in committed[id])
                {
                    var match = actual.FindIndex(coding => JsonNode.DeepEquals(coding, label));
                    match.ShouldBeGreaterThanOrEqualTo(0, $"trial {trial}, owner {id}: a committed Coding is missing or changed");
                    actual.RemoveAt(match);
                }
            }

            emitted.Keys.ShouldBe(expectedOwners, ignoreOrder: true);
        }
    }

    [Fact]
    public void GivenASuppliedResource_WhenPruningChangesOneOfTwoSecurityCodings_ThenOnlyThatEntryIsWithheld()
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        bundle.AddEntry(JsonNode.Parse("""
            {"resourceType":"Observation","status":"final","meta":{"security":[{"code":"keep"},
              {"code":"partial","extension":[{"url":"urn:test:label","valueReference":{"reference":"#missing"}}]}]}}
            """)!.AsObject(), LabelOrigin);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Patient","active":true}""")!.AsObject(), WriterSession.Origin);

        var entries = bundle.Build()["entry"]!.AsArray();
        ((string?)entries.ShouldHaveSingleItem()!["resource"]!["resourceType"]).ShouldBe("Patient");
        session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.MappingName == "label" && i.Line == 17);
    }

    [Fact]
    public void GivenAWriterLinkInsideASecurityCoding_WhenNumberedEmissionOmitsTheLink_ThenTheOwnerIsWithheld()
    {
        var session = new WriterSession();
        var writer = session.Create("Observation");
        session.Write(writer, writer.Root, "status", "final");
        var target = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        session.Write(writer, target.Root, "status", "final");
        var reference = writer.Resolve(writer.Root, "meta.security.extension.where(url='urn:test:label').value.ofType(Reference)", false, LabelOrigin).ShouldNotBeNull();
        writer.SetReference(reference, target).ShouldBeTrue();
        var member = session.Resolve(writer, writer.Root, "hasMember");
        writer.SetReference(member, target).ShouldBeTrue();
        writer.SetReference(member, writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull(), replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeNull();
        session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.MappingName == "label");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GivenASuppliedContainedOwner_WhenItLosesALabel_ThenTheParentIsWithheldEvenWithoutALabelOfItsOwn(bool parentLabel, bool otherContent)
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        var resource = JsonNode.Parse("""
            {"resourceType":"Observation","status":"final","focus":[{"reference":"#a"}],"contained":[
              {"resourceType":"Patient","id":"a","meta":{"security":[{"extension":[{"url":"urn:test","valueReference":{"reference":"#missing"}}]}]}}]}
            """)!.AsObject();
        if (parentLabel)
        {
            resource["meta"] = JsonNode.Parse("""{"security":[{"extension":[{"url":"urn:test","valueReference":{"reference":"#a"}}]}]}""");
        }
        if (otherContent)
        {
            resource["contained"]![0]!["active"] = true;
        }

        bundle.AddEntry(resource, LabelOrigin);
        var output = bundle.Build();
        output.ContainsKey("entry").ShouldBeFalse();
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(1);
    }

    [Fact]
    public void GivenASuppliedNestedBundle_WhenAnEntryLosesItsLabel_ThenItsSiblingAndOnlyItsSiblingIsReturned()
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        bundle.AddEntry(JsonNode.Parse("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:test:first","resource":{"resourceType":"Observation","status":"final",
               "meta":{"security":[{"extension":[{"url":"urn:test","valueReference":{"reference":"#missing"}}]}]}}},
              {"resource":{"resourceType":"Patient","active":true}}]}
            """)!.AsObject(), LabelOrigin);
        bundle.Build()["entry"]![0]!["resource"]!["entry"].ShouldBeJson("""[{"resource":{"resourceType":"Patient","active":true}}]""");
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(1);
    }

    private static void Commit(FhirTargetWriter writer, FhirWriteTarget root, JsonObject coding)
    {
        var label = writer.Resolve(root, "meta.security", true, LabelOrigin).ShouldNotBeNull();
        writer.SetValue(label, "Coding", coding, null).ShouldBeTrue();
    }
}
