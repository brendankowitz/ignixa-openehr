// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The JSON nesting budget: whatever a write builds, the resource it lands in serializes through <see cref="FhirJson"/>
/// (64 open objects and arrays) when published in a Bundle, also as a contained resource. A write past the budget is
/// refused, positioned and value-free, and other entries are still published.
/// </summary>
public class WriteDepthTests
{
    private static readonly FhirWriteOrigin DeepOrigin = new("deep mapping", new Model.SourceLocation("deep.yml", 21, 4), "deep", "/source/deep");

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(30)]
    [InlineData(5000)]
    public void GivenALabel_WhenResolvingPastTheBudgetAtOnce_ThenOnlyInBudgetOccurrencesAreStaged(int extensions)
    {
        var (bundle, writer) = BundleWithOwner();
        var label = _session.Resolve(writer, writer.Root, "meta.security");
        _session.Write(writer, label, "code", "sample-label");
        var path = string.Join(".", Enumerable.Repeat("extension", extensions));

        // The label is inside six containers; only 29 repeating steps can fit. Fail on the first extra
        // attachment, even on an unfixed writer, rather than relying on a timeout or exhausting the stack.
        var records = 0;
        writer.Journal.BeforeRecord = () => (++records).ShouldBeLessThanOrEqualTo(29);
        writer.Resolve(label, path, false, DeepOrigin).ShouldBeNull();
        writer.Journal.BeforeRecord = null;
        label.Node.ChildrenOf("extension").ShouldBeEmpty();

        var json = FhirJson.ToJson(bundle.Build());
        json.ShouldContain("\"resourceType\":\"Patient\"");
        json.ShouldNotContain("\"resourceType\":\"Observation\"");
        var refusal = _session.Issues.First();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirDepthLimit, FhirConnectIssueCodes.ResourceWithheld]);
        refusal.Message.ShouldContain("64 JSON levels");
        _session.Issues.ShouldAllBe(issue => issue.FhirPath == label.Path + "." + path
            && issue.MappingName == "deep" && issue.Line == 21 && !issue.Message.Contains("sample-label"));
    }

    [Theory]
    [InlineData(29, "extension.unknown")]
    [InlineData(27, "extension.extension.extension.unknown")]
    public void GivenAnOverBudgetSelectorBranch_WhenResolving_ThenTheRestOfTheBranchIsNotEvaluated(int extensions, string branch)
    {
        var (_, writer) = BundleWithOwner();
        var label = _session.Resolve(writer, writer.Root, "meta.security");
        // The selected occurrence fits, but the branch exhausts its budget before the unknown suffix. Counting
        // names alone is insufficient in the second case: four names remain, but the extension arrays cost extra.
        var path = string.Join(".", Enumerable.Repeat("extension", extensions)) + $".where({branch}='sample-literal')";

        writer.Resolve(label, path, false, DeepOrigin).ShouldBeNull();

        var refusal = _session.Issues.First();
        refusal.Code.ShouldBe(FhirConnectIssueCodes.FhirDepthLimit);
        refusal.Message.ShouldNotContain("sample-literal");
        _session.Issues.Last().Code.ShouldBe(FhirConnectIssueCodes.ResourceWithheld);
    }

    [Theory]
    [InlineData(28, "goalId", true)]
    [InlineData(29, "title", true)]
    [InlineData(29, "goalId", false)]
    public void GivenNestedRepeatingActionsInAContainedResource_WhenARepeatingPrimitiveEndsThePath_ThenItsArrayIsCharged(int actions, string leaf, bool accepted)
    {
        var (bundle, writer) = BundleWithOwner();
        var plan = writer.CreateContained("PlanDefinition", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(_session.Resolve(writer, writer.Root, "focus", createNew: true), plan).ShouldBeTrue();
        _session.Write(writer, plan.Root, "status", "active");

        // Each repeating action opens an array and an object; a repeating goalId opens one more array, a title none.
        var path = string.Concat(Enumerable.Repeat("action.", actions)) + leaf;
        var target = writer.Resolve(plan.Root, path, false, DeepOrigin);
        if (accepted)
        {
            writer.SetPrimitive(target.ShouldNotBeNull(), "sample-leaf").ShouldBeTrue();
        }
        else
        {
            target.ShouldBeNull();
        }

        AssertPublished(bundle, accepted);
    }

    [Theory]
    [InlineData(29, true)]
    [InlineData(30, false)]
    public void GivenNestedRepeatingActions_WhenWrittenAsOneValue_ThenTheSameBudgetApplies(int actions, bool accepted)
    {
        var (bundle, writer) = BundleWithOwner();
        var plan = writer.CreateContained("PlanDefinition", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(_session.Resolve(writer, writer.Root, "focus", createNew: true), plan).ShouldBeTrue();
        _session.Write(writer, plan.Root, "status", "active");
        var action = new JsonObject { ["title"] = "sample-leaf" };
        for (var level = 1; level < actions; level++)
        {
            action = new JsonObject { ["action"] = new JsonArray(action) };
        }

        var origin = writer.Resolve(plan.Root, string.Empty, false, DeepOrigin).ShouldNotBeNull();
        writer.SetValue(origin, "PlanDefinition", new JsonObject { ["action"] = new JsonArray(action) }, null).ShouldBe(accepted);

        AssertPublished(bundle, accepted);
    }

    [Theory]
    [InlineData("code.", 29, true)]
    [InlineData("", 30, false)]
    public void GivenAReferenceAtTheBudget_WhenItIsLinked_ThenItsImplicitReferenceObjectIsChargedBeforeStaging(string prefix, int extensions, bool accepted)
    {
        var (bundle, writer) = BundleWithOwner();
        var patient = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, patient.Root, "active", "true");
        writer.SetReference(_session.Resolve(writer, writer.Root, "subject"), patient).ShouldBeTrue();

        // Through code (a singleton object), the Reference object of 29 extension levels opens the 64th container;
        // without it, 30 levels leave the Reference position itself in budget but its object one past it.
        var path = prefix + string.Concat(Enumerable.Repeat("extension.", extensions)) + "value.ofType(Reference)";
        var reference = writer.Resolve(writer.Root, path, false, DeepOrigin).ShouldNotBeNull();
        writer.SetReference(reference, patient).ShouldBe(accepted);

        AssertPublished(bundle, accepted, "\"valueReference\":{\"reference\":\"#1\"}");
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(31, false)]
    public void GivenNestedSelectorSteps_WhenResolvedAtOnceOrStepByStep_ThenBothRoutesGetTheSameDecision(int levels, bool accepted)
    {
        var steps = Enumerable.Range(1, levels).Select(level => $"extension.where(url='urn:test:{level}')").Append("value.ofType(string)").ToList();
        foreach (var stepwise in new[] { false, true })
        {
            var session = new WriterSession();
            var bundle = new FhirBundleBuilder(session.Issues);
            var writer = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
            session.Write(writer, writer.Root, "status", "final");
            FhirWriteTarget? target = writer.Root;
            foreach (var step in stepwise ? steps : [string.Join(".", steps)])
            {
                target = target is null ? null : writer.Resolve(target, step, false, DeepOrigin);
            }

            // Sibling literals at one level are charged at that level, not added to the path's own depth.
            (target is not null).ShouldBe(accepted, $"stepwise: {stepwise}");
            if (target is not null)
            {
                writer.SetPrimitive(target, "sample-leaf").ShouldBeTrue();
            }

            var json = FhirJson.ToJson(bundle.Build());
            json.Contains("sample-leaf", StringComparison.Ordinal).ShouldBe(accepted);
            json.Contains("\"status\":\"final\"", StringComparison.Ordinal).ShouldBeTrue();
        }
    }

    private (FhirBundleBuilder Bundle, FhirTargetWriter Writer) BundleWithOwner()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Patient","active":true}""")!.AsObject(), WriterSession.Origin);
        var writer = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, writer.Root, "status", "final");
        return (bundle, writer);
    }

    private void AssertPublished(FhirBundleBuilder bundle, bool accepted, string written = "sample-leaf")
    {
        // Serializing must not throw, and a refusal costs only the refused write: both entries are published.
        var json = FhirJson.ToJson(bundle.Build());
        json.Contains("\"resourceType\":\"Patient\"", StringComparison.Ordinal).ShouldBeTrue();
        json.Contains("\"status\":\"final\"", StringComparison.Ordinal).ShouldBeTrue();
        json.Contains(written, StringComparison.Ordinal).ShouldBe(accepted);
        if (accepted)
        {
            _session.Issues.ShouldBeEmpty();
            return;
        }

        var refusal = _session.Issues.ShouldHaveSingleItem();
        (refusal.Code, refusal.MappingName, refusal.File, refusal.Line, refusal.OpenEhrPath).ShouldBe(
            (FhirConnectIssueCodes.FhirDepthLimit, "deep", "deep.yml", 21, "/source/deep"));
        refusal.Message.ShouldNotContain("sample-leaf");
    }
}
