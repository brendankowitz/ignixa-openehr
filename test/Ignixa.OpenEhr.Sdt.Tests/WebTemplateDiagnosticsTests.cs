// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

public class WebTemplateDiagnosticsTests
{
    [Fact]
    public void GivenPathAtLimit_WhenClipped_ThenItIsUnchanged()
    {
        var path = new string('a', 512);

        WebTemplateDiagnostics.ClipPath(path).ShouldBe(path);
    }

    [Fact]
    public void GivenPathOverLimit_WhenClipped_ThenItIsCutTo512UnitsEndingInDots()
    {
        var clipped = WebTemplateDiagnostics.ClipPath(new string('a', 513));

        clipped.ShouldBe(new string('a', 509) + "...");
        clipped.Length.ShouldBe(512);
    }

    [Fact]
    public void GivenPairStraddlingTheCut_WhenClipped_ThenThePairIsNotSplit()
    {
        // The pair occupies units 508 and 509; a cut after 509 units would keep only its high surrogate.
        var path = new string('a', 508) + "\U0001F600" + new string('b', 10);

        WebTemplateDiagnostics.ClipPath(path).ShouldBe(new string('a', 508) + "...");
    }

    [Fact]
    public void GivenPairEndingAtTheCut_WhenClipped_ThenThePairIsKept()
    {
        var path = new string('a', 507) + "\U0001F600" + new string('b', 10);

        WebTemplateDiagnostics.ClipPath(path).ShouldBe(new string('a', 507) + "\U0001F600...");
    }

    [Fact]
    public void GivenLongPath_WhenIssueCreated_ThenItsPathIsClipped()
    {
        var issue = new WebTemplateIssue(new string('x', 600), "missing-term", "A term is missing.");

        issue.Path.ShouldBe(new string('x', 509) + "...");
        issue.Code.ShouldBe("missing-term");
        issue.Message.ShouldBe("A term is missing.");
    }

    [Fact]
    public void GivenWarningsUpToTheCap_WhenCollected_ThenAllAreKeptInOrder()
    {
        var diagnostics = new WebTemplateDiagnostics();

        for (var i = 0; i < WebTemplateDiagnostics.MaxWarnings; i++)
        {
            diagnostics.Warn("/p" + i, "missing-term", "A term is missing.");
        }

        diagnostics.Issues.Count.ShouldBe(1024);
        diagnostics.Issues[0].Path.ShouldBe("/p0");
        diagnostics.Issues[1023].Path.ShouldBe("/p1023");
    }

    [Fact]
    public void GivenOneWarningOverTheCap_WhenCollected_ThenOneDiagnosticLimitWarningEndsTheList()
    {
        var diagnostics = new WebTemplateDiagnostics();

        for (var i = 0; i < WebTemplateDiagnostics.MaxWarnings + 1; i++)
        {
            diagnostics.Warn("/p" + i, "missing-term", "A term is missing.");
        }

        diagnostics.Issues.Count.ShouldBe(1025);
        diagnostics.Issues[1023].Path.ShouldBe("/p1023");
        diagnostics.Issues[1024].ShouldBe(new WebTemplateIssue("/", "diagnostic-limit", "The diagnostic limit was exceeded."));
    }

    [Fact]
    public void GivenManyWarningsOverTheCap_WhenCollected_ThenNoMoreAreRecorded()
    {
        var diagnostics = new WebTemplateDiagnostics();

        for (var i = 0; i < WebTemplateDiagnostics.MaxWarnings + 50; i++)
        {
            diagnostics.Warn("/p" + i, "missing-term", "A term is missing.");
        }

        diagnostics.Issues.Count.ShouldBe(1025);
        diagnostics.Issues.Count(issue => issue.Code == "diagnostic-limit").ShouldBe(1);
    }

    [Fact]
    public void GivenLongPathWarning_WhenCollected_ThenThePathIsClipped()
    {
        var diagnostics = new WebTemplateDiagnostics();

        diagnostics.Warn(new string('p', 4000), "unrepresented-constraint", "A constraint is not represented.");

        diagnostics.Issues.ShouldHaveSingleItem().Path.Length.ShouldBe(512);
    }
}
