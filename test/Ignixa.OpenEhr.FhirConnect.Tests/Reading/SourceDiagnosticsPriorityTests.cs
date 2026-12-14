// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// The issue cap's priority notices (<see cref="SourceDiagnostics.AddPriority"/>): at most two, always listed within
/// <see cref="SourceLimits.MaxIssues"/> however many ordinary issues came first, never displaced by a fatal issue, and
/// any beyond the bound treated as ordinary; and their interaction with the source's refusal
/// (<see cref="SourceDiagnostics.AddRefusal"/>), the first fatal issue and the reserved limit slot.
/// </summary>
public class SourceDiagnosticsPriorityTests
{
    private static SourceDiagnostics Full()
    {
        var diagnostics = new SourceDiagnostics();
        for (var i = 0; i < SourceLimits.MaxIssues + 10; i++)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnresolvedReference, "ordinary " + i.ToString(CultureInfo.InvariantCulture), null, Fidelity.Unmapped);
        }

        return diagnostics;
    }

    [Fact]
    public void GivenAFullList_WhenTwoPriorityNoticesAndThenAFatalAreAdded_ThenAllThreeAreListedWithinTheCap()
    {
        var diagnostics = Full();

        diagnostics.AddPriority(FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.MappingSkipped, "first", null, Fidelity.Unmapped);
        diagnostics.AddPriority(FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.MappingSkipped, "second", null, Fidelity.Unmapped);
        diagnostics.Add(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.TemplateConstraint, "fatal", null, Fidelity.Unmapped);

        var messages = diagnostics.Issues.Select(issue => issue.Message).ToList();
        messages.ShouldContain("first");
        messages.ShouldContain("second");
        messages.ShouldContain("fatal");
        diagnostics.Issues.Count.ShouldBeLessThanOrEqualTo(SourceLimits.MaxIssues);
        diagnostics.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.InputLimit).ShouldBe(1);
    }

    [Fact]
    public void GivenPriorityNoticesListedBeforeTheListFills_WhenAFatalComesLast_ThenItDisplacesAnOrdinaryIssueNotANotice()
    {
        var diagnostics = new SourceDiagnostics();
        diagnostics.AddPriority(FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.MappingSkipped, "first", null, Fidelity.Unmapped);
        for (var i = 0; i < SourceLimits.MaxIssues; i++)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnresolvedReference, "ordinary", null, Fidelity.Unmapped);
        }

        diagnostics.AddPriority(FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.MappingSkipped, "second", null, Fidelity.Unmapped);
        diagnostics.Add(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.TemplateConstraint, "fatal", null, Fidelity.Unmapped);

        diagnostics.Issues.Select(issue => issue.Message).Where(message => message is "first" or "second" or "fatal").ShouldBe(["first", "second", "fatal"], ignoreOrder: true);
        diagnostics.Issues.Count.ShouldBeLessThanOrEqualTo(SourceLimits.MaxIssues);
    }

    [Fact]
    public void GivenAFullList_WhenARefusalComesWithPriorityNoticesAFatalAndALimit_ThenAllAreListedWithinTheCap()
    {
        var diagnostics = Full();

        diagnostics.AddPriority(FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.MappingSkipped, "first", null, Fidelity.Unmapped);
        diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, "refusal", null);
        diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, "second refusal", null);
        diagnostics.AddPriority(FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.MappingSkipped, "second", null, Fidelity.Unmapped);
        diagnostics.Add(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.TemplateConstraint, "fatal", null, Fidelity.Unmapped);
        diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit, "limit", null, Fidelity.Unmapped);

        var messages = diagnostics.Issues.Select(issue => issue.Message).ToList();
        messages.Where(message => message is "first" or "second" or "refusal" or "fatal" or "limit").ShouldBe(["first", "second", "refusal", "fatal", "limit"], ignoreOrder: true);
        messages.ShouldNotContain("second refusal");
        diagnostics.Issues.Count.ShouldBeLessThanOrEqualTo(SourceLimits.MaxIssues);
        diagnostics.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.InputLimit).ShouldBe(1);
    }

    [Fact]
    public void GivenAFullList_WhenMoreThanTheBoundOfPriorityNoticesIsAdded_ThenOnlyTheBoundIsListed()
    {
        var diagnostics = Full();

        for (var i = 0; i < SourceDiagnostics.MaxPriority + 1; i++)
        {
            diagnostics.AddPriority(FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.MappingSkipped, "notice " + i.ToString(CultureInfo.InvariantCulture), null, Fidelity.Unmapped);
        }

        diagnostics.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped).ShouldBe(SourceDiagnostics.MaxPriority);
        diagnostics.Issues.Count.ShouldBeLessThanOrEqualTo(SourceLimits.MaxIssues);
    }
}
