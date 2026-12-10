// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The template gate recognises the validator's work-limit and diagnostic-limit findings by their typed
/// <see cref="TemplateValidationIssue.LimitReason"/>, not by Core's wording or code. The issues come from Core itself, since
/// the reason cannot be set from here; the text that used to identify them is then replaced.
/// </summary>
public sealed class TemplateGateLimitReasonTests
{
    private const string WorkLimit = "/: The composition exceeds the server's template validation work limit. (unsupported-constraint)";

    [Fact]
    public void GivenWorkLimitIssueWhoseMessageIsReworded_WhenDescribing_ThenItIsStillTheWorkLimitSentenceAtTheRoot()
    {
        TemplateValidationIssue issue = WorkLimitIssueFromCore();
        TemplateValidationIssue reworded = issue with { Message = "something else" };

        TemplateGate.Describe(issue, []).ShouldBe(WorkLimit);
        TemplateGate.Describe(reworded, []).ShouldBe(WorkLimit);
    }

    [Fact]
    public void GivenWorkLimitIssueWhoseMessageIsReworded_WhenAskingIfItEndsTheCheck_ThenItIsTerminal()
    {
        TemplateValidationIssue reworded = WorkLimitIssueFromCore() with { Message = "something else" };

        TemplateGate.IsTerminal(reworded).ShouldBeTrue();
    }

    [Fact]
    public void GivenUnsupportedConstraintWithoutALimitReason_WhenDescribing_ThenItKeepsTheGenericSentenceAndIsNotTerminal()
    {
        TemplateValidationIssue issue = new("/content", "unsupported-constraint", "The template validation work budget was exceeded.");

        TemplateGate.Describe(issue, []).ShouldBe("/content: The OPT uses a constraint this server cannot validate. (unsupported-constraint)");
        TemplateGate.IsTerminal(issue).ShouldBeFalse();
    }

    [Fact]
    public void GivenDiagnosticLimitIssueWhoseCodeAndMessageAreChanged_WhenDescribing_ThenItIsStillTheDiagnosticLimitSentenceAtTheRootAndNotTerminal()
    {
        TemplateValidationIssue issue = DiagnosticLimitIssueFromCore();
        TemplateValidationIssue changed = issue with { Code = "renamed-limit", Message = "something else" };

        TemplateGate.Describe(issue, []).ShouldBe("/: The findings exceed the diagnostic text limit; the remaining findings are not reported. (diagnostic-limit)");
        TemplateGate.Describe(changed, []).ShouldBe("/: The findings exceed the diagnostic text limit; the remaining findings are not reported. (renamed-limit)");
        TemplateGate.IsTerminal(changed).ShouldBeFalse();
    }

    [Fact]
    public void GivenIssueWithCodeDiagnosticLimitButNoLimitReason_WhenDescribing_ThenItIsRenderedAsAnOrdinaryUnknownCode()
    {
        TemplateValidationIssue issue = new("/content", "diagnostic-limit", "text");

        TemplateGate.Describe(issue, []).ShouldBe("/content: The composition does not satisfy the template. (diagnostic-limit)");
    }

    private static TemplateValidationIssue WorkLimitIssueFromCore()
    {
        TemplateValidationIssue issue = TemplateValidator.Validate(
            OpenEhrTestRm.Composition(), ParseDefaultTemplate(), new TemplateValidationOptions { MaxWorkUnits = 1 })[^1];
        issue.LimitReason.ShouldBe(TemplateValidationLimitReason.WorkBudgetExceeded);
        return issue;
    }

    // As in TemplateValidationWorkLimitTests: parser warnings charge the validator more text than its diagnostic limit.
    private static TemplateValidationIssue DiagnosticLimitIssueFromCore()
    {
        string rmType = "DV_TEXT_" + new string('Q', 120);
        string xml = OptText.TestTemplate("ignixa_gate_diagnostic_limit.en.v1", string.Concat(Enumerable.Range(0, 970).Select(_ =>
            $"\n<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{rmType}</rm_type_name><occurrences>{OptText.Interval(1, 1)}</occurrences><node_id/></children>")));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        TemplateValidationIssue issue = TemplateValidator.Validate(OpenEhrTestRm.Composition(), OperationalTemplateParser.Parse(stream))[^1];
        issue.LimitReason.ShouldBe(TemplateValidationLimitReason.DiagnosticBudgetExceeded);
        return issue;
    }

    private static OperationalTemplate ParseDefaultTemplate()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(OpenEhrTestRm.TemplateOptXml()));
        return OperationalTemplateParser.Parse(stream);
    }
}
