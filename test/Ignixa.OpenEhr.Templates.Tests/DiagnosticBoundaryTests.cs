// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

public class DiagnosticBoundaryTests
{
    [Fact]
    public void GivenAClippedWarningNodeId_WhenTheCutFallsInsideAScalar_ThenTheExcerptIsWellFormed()
    {
        var prefix = new string('a', 124);
        var id = prefix + "\U0001f331-tail";
        var warning = Fixtures.ParseXml(Template(definitionContent: StrayElement(id))).Issues.Single();

        warning.NodeId.ShouldBe(prefix + "...");
        warning.Message.ShouldContain(prefix + "...)");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenTwoParserWarnings_WhenTextFitsExactlyOrMissesByOne_ThenTheBoundaryIsPositioned(int offset)
    {
        var xml = Template(definitionContent: StrayElement("at0001") + "\n" + StrayElement("at0002"));
        var ordinary = Fixtures.ParseXml(xml).Issues;
        ordinary.Count.ShouldBe(2);
        int cost = ordinary.Sum(i => i.Code.Length + i.Message.Length + i.NodeId!.Length);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var budget = new DiagnosticBudget(DiagnosticBudget.Reserve + cost + offset);

        if (offset == 0)
        {
            OperationalTemplateParser.Parse(stream, xml.Length, budget).Issues.ShouldBe(ordinary);
        }
        else
        {
            var error = Should.Throw<OperationalTemplateParseException>(() => OperationalTemplateParser.Parse(stream, xml.Length, budget));
            error.Reason.ShouldBe("The diagnostic text limit was exceeded.");
            (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.LastIndexOf("<children", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void GivenOneWarningWorthOfText_WhenValidationContinues_ThenTheNextFindingIsTheOnlyMarker()
    {
        var template = Fixtures.ParseXml(Template(definitionContent: StrayElement("at0001")));
        var warning = template.Issues.Single();
        var first = new TemplateValidationIssue("/", warning.Code, $"OPT {warning.LineNumber}:{warning.LinePosition}: {warning.Message}");
        int cost = 1 + first.Code.Length + first.Message.Length;

        var issues = TemplateValidator.ValidateCore(new Composition(), template, new TemplateValidationOptions(), null,
            CancellationToken.None, new DiagnosticBudget(DiagnosticBudget.Reserve + cost));

        issues.ShouldBe([first, new TemplateValidationIssue("/", "diagnostic-limit", "The diagnostic text limit was exceeded.")]);
        issues[0].LimitReason.ShouldBe(TemplateValidationLimitReason.None);
        issues[1].LimitReason.ShouldBe(TemplateValidationLimitReason.DiagnosticBudgetExceeded);
    }

    [Fact]
    public void GivenWarningFollowedByMalformedOntology_WhenTheWarningUsesTheAllowance_ThenTheErrorRetainsItsPosition()
    {
        var definition = StrayElement("at0001");
        var warning = Fixtures.ParseXml(Template(definitionContent: definition)).Issues.Single();
        var xml = Template(definitionContent: definition, afterDefinition: "<component_ontologies/>");
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var budget = new DiagnosticBudget(DiagnosticBudget.Reserve + warning.Code.Length + warning.Message.Length + warning.NodeId!.Length);

        var error = Should.Throw<OperationalTemplateParseException>(() => OperationalTemplateParser.Parse(stream, xml.Length, budget));

        error.Reason.ShouldBe("The diagnostic text limit was exceeded.");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf("<component_ontologies", StringComparison.Ordinal)));
    }
}
