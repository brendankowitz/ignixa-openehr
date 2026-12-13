// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths.Tests;

public class DiagnosticContractTests
{
    [Fact]
    public void GivenLongAttribute_WhenReportingDeclaration_ThenOnlyThatSegmentIsClipped()
    {
        var attribute = new string('a', 140);
        var template = TemplateXml.Parse(TemplateXml.Attribute(attribute, TemplateXml.Ref("ELEMENT", "at0001", "/missing")));

        var issue = TemplateValidator.Validate(new Composition(), template).Single(i => i.Code == "internal-reference");

        issue.Path.ShouldBe("/" + new string('a', 125) + "...[at0001]");
    }

    [Fact]
    public void GivenLongReferenceType_WhenReportingResolution_ThenMetadataSurroundingTheExcerptIsPreserved()
    {
        var type = new string('T', 140);
        var template = TemplateXml.Parse(TemplateXml.Attribute("content", TemplateXml.Ref(type, "at0001", "/missing")));

        var issue = TemplateValidator.Validate(new Composition(), template).Single(i => i.Code == "internal-reference");

        issue.Message.ShouldBe($"ARCHETYPE_INTERNAL_REF {new string('T', 125)}... at0001 to '/missing' in " +
            $"{TemplateXml.CompositionId}: no constraint is at '/missing'.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenLongTarget_WhenResolvingNamesOrWholeMembers_ThenBothTargetExcerptsSurvivePropagation(bool name)
    {
        var target = "/" + new string('a', 139);
        var nested = TemplateXml.Attribute("value", TemplateXml.Ref("STRING", "at0003", target));
        var attribute = name
            ? TemplateXml.Attribute("name", TemplateXml.Object("DV_TEXT", "at0002", nested))
            : TemplateXml.Attribute("context", TemplateXml.Object("EVENT_CONTEXT", "",
                TemplateXml.Attribute("end_time", TemplateXml.Object("DV_DATE_TIME", "at0002", nested))));
        var template = TemplateXml.Parse(attribute);
        var builder = new CompositionBuilder(template, new ConstructionContext(null, null, null, null, null, null, null, null));
        if (!name)
        {
            var handle = builder.Bind(ArchetypePath.Parse("/context").Path!);
            builder.SetValue(handle, ArchetypePath.Parse("end_time").Path!, new DvDateTime { Value = "2026-12-10" });
        }

        var result = builder.Finalize();

        result.Composition.ShouldBeNull();
        var issue = result.Issues.Single(i => i.Path == (name ? "/name/value" : "/context/end_time/value"));
        var excerpt = "/" + new string('a', 124) + "...";
        issue.Message.ShouldBe($"ARCHETYPE_INTERNAL_REF STRING at0003 to '{excerpt}' in {TemplateXml.CompositionId}: no constraint is at '{excerpt}'.");
    }

    [Fact]
    public void GivenLongAttribute_WhenWorkRunsOut_ThenTheWorkFindingUsesTheSamePathRenderer()
    {
        var template = TemplateXml.Parse(TemplateXml.Attribute(new string('a', 140)));

        var issue = TemplateValidator.Validate(new Composition(), template, new TemplateValidationOptions { MaxWorkUnits = 1 }).Single();

        issue.ShouldBe(new TemplateValidationIssue("/" + new string('a', 125) + "...", "unsupported-constraint",
            "The template validation work budget was exceeded."));
    }

    [Fact]
    public void GivenLongPredicateToken_WhenParsing_ThenExcerptRetainsOriginalSpan()
    {
        var token = new string('x', 140);

        var issue = ArchetypePath.Parse($"/content[{token}]").Issues.ShouldHaveSingleItem();

        issue.Span.ShouldBe(new ArchetypePathSpan(9, 140));
        issue.Message.ShouldBe($"'{new string('x', 125)}...' is not a node id, an archetype id, name/value='...' or a position.");
    }

    [Fact]
    public void GivenShortNameInLongSegment_WhenReportingRequest_ThenItsSyntaxIsPreserved()
    {
        var name = new string('n', 125);
        var text = $"/missing[name/value='{name}']";
        var builder = new CompositionBuilder(TemplateXml.Parse(), new ConstructionContext(null, null, null, null, null, null, null, null));
        builder.Bind(ArchetypePath.Parse(text).Path!);

        builder.Finalize().Issues.Single(i => i.Message.StartsWith("Attribute 'missing'", StringComparison.Ordinal))
            .Path.ShouldBe(text);
    }

    [Fact]
    public void GivenStagingDebits_WhenFinalizing_ThenThePlanSharesTheRemainder()
    {
        var template = TemplateXml.Parse();
        var staged = new BuildDiagnostics(new DiagnosticBudget(DiagnosticBudget.Reserve + 6));
        staged.Add(DiagnosticPath.Root, "first");
        var plan = new CompositionPlan(template, new ConstructionContext(null, null, null, null, null, null, null, null), staged.Snapshot());

        var result = plan.Build([]);

        result.Composition.ShouldBeNull();
        result.Issues.ShouldBe([new BuildIssue("/", "first"), new BuildIssue("/", "The diagnostic text limit was exceeded.")]);
    }

    [Fact]
    public void GivenIncompleteRmMembers_WhenReportingMandatoryFields_ThenOrderAndWordingMatchTheRegistryValidator()
    {
        var root = new PlannedOccurrence(DiagnosticPath.Root, null, null, null, null, null, null);
        var shared = new DvIdentifier();
        object[] inputs = [
            new PartyIdentified { Identifiers = [shared, null!, shared] },
            new GenericContentItem { OtherDetails = new Dictionary<string, string> { ["unit"] = null! } },
            new History<ItemTree> { Events = [null!] },
        ];
        foreach (var value in inputs)
        {
            var expected = RmValidator.CheckMandatory(value).Select(i => new BuildIssue(i.Path, i.Message)).ToArray();
            expected.ShouldNotBeEmpty();
            var findings = new BuildDiagnostics(new DiagnosticBudget());
            BuildMandatory.Check(value, root, findings);
            findings.Issues.ShouldBe(expected);
        }
    }
}
