// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The final gate's template validation findings (D1, F130): each one about the composition is a fatal
/// <c>template-constraint</c> about the source data, and the validator's own diagnostic limit is a fatal
/// <see cref="FhirConnectIssueCategory.Limit"/> issue that the issue list's limit slot keeps listed. The template's
/// repeating ELEMENT holds a DV_TEXT whose value must be <c>allowed</c>, a primitive constraint the plan does not check
/// before construction (F112), so every staged <c>x</c> reaches the gate.
/// </summary>
public class OpenEhrFinalGateTests
{
    private const string TemplateId = "fhirconnect.gate.en.v1";
    private const string Item = "/context/other_context[at0001]/items[at0002]";

    private static readonly Lazy<OperationalTemplate> Parsed = new(Parse);

    [Fact]
    public void GivenValuesOutsideTheirTemplateDomain_WhenBuilt_ThenEachFindingIsAFatalSourceDataTemplateConstraint()
    {
        var (composition, diagnostics) = Build(3);

        composition.ShouldBeNull();
        diagnostics.Issues.Select(issue => (issue.Severity, issue.Code, issue.Category, issue.OpenEhrPath)).ShouldBe(
            [.. Enumerable.Range(1, 3).Select(i => (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.TemplateConstraint, FhirConnectIssueCategory.SourceData, (string?)$"{Item}[{i}]/value/value"))]);
    }

    [Fact]
    public void GivenMoreFindingsThanTheValidatorCanList_WhenBuilt_ThenItsDiagnosticLimitIsAListedLimitIssue()
    {
        var (composition, diagnostics) = Build(3_000);

        composition.ShouldBeNull();
        diagnostics.Issues.Count.ShouldBeLessThanOrEqualTo(SourceLimits.MaxIssues);
        var limit = diagnostics.Issues.Where(issue => issue.Category == FhirConnectIssueCategory.Limit && issue.Severity == FhirConnectIssueSeverity.Fatal)
            .ShouldHaveSingleItem(string.Join("\n", diagnostics.Issues.TakeLast(3)));
        limit.Code.ShouldBe(FhirConnectIssueCodes.TemplateConstraint);
        limit.Message.ShouldBe("template validation found more than its diagnostic limit lets it list; the composition does not conform to its template");
        limit.OpenEhrPath.ShouldBeNull();
    }

    private static (Composition? Composition, SourceDiagnostics Diagnostics) Build(int values)
    {
        var fixture = new PlanFixture(Parsed.Value);
        var element = fixture.Target(Item);
        for (var i = 0; i < values; i++)
        {
            fixture.Stage(1, OpenEhrScope.Root.Enter(element, i), (Item + "/value", PlanFixture.Text("x"))).ShouldBeTrue();
        }

        return (fixture.Plan.Build(PlanFixture.Context() with { TemplateId = TemplateId }, CancellationToken.None), fixture.Diagnostics);
    }

    private static OperationalTemplate Parse()
    {
        var text = Complex("DV_TEXT", string.Empty, Occurrences(1, 1),
            Required("value", $"<children xsi:type=\"C_PRIMITIVE_OBJECT\"><rm_type_name>STRING</rm_type_name>{Occurrences(1, 1)}<node_id></node_id><item xsi:type=\"C_STRING\"><list>allowed</list></item></children>"));
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{TemplateId}</value></template_id>
              <concept>Gate</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {Single("context",
                    Complex("EVENT_CONTEXT", string.Empty, Occurrences(0, 1),
                        Single("other_context",
                            Complex("ITEM_TREE", "at0001", Occurrences(0, 1),
                                Multiple("items", 0, null,
                                    Complex("ELEMENT", "at0002", Occurrences(0, null), Single("value", text)))))))}
                <archetype_id><value>openEHR-EHR-COMPOSITION.gate.v1</value></archetype_id>
                {Terms(("at0000", "Gate"), ("at0001", "Tree"), ("at0002", "Item"))}
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var template = OperationalTemplateParser.Parse(stream);
        template.Issues.ShouldBeEmpty();
        return template;
    }
}
