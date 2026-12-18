// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Tests.Context;

/// <summary>
/// What context resolution and its default fan-out cost: explicit locatables shadowing many context fields, and context
/// links copied to many targets, each charged per copy for its nodes and its text, at the measured need and one less.
/// </summary>
public class SdtContextBudgetTests
{
    private const string Short = "ehr://p";

    /// <summary>Stages <paramref name="flat"/>, resolves its context and creates every default once, as the materializer does.</summary>
    private static (SdtLedger? Ledger, SdtIssue? Issue) Run(string flat, SdtFormatOptions? options = null)
    {
        options = (options ?? new SdtFormatOptions()) with { Clock = new CountingClock(ContextHarness.Now) };
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, ContextTemplates.Action, options);
        if (!staged.IsSuccess)
        {
            return (staged.Ledger, staged.Issue);
        }

        try
        {
            Materialize(SdtContextResolver.Resolve(staged.Document, staged.Ledger), staged.Ledger);
            return (staged.Ledger, null);
        }
        catch (SdtRefusalException refusal)
        {
            return (staged.Ledger, refusal.Issue);
        }
    }

    private static void Materialize(SdtContextPlan plan, SdtLedger ledger)
    {
        foreach (SdtContextTarget target in plan.Targets)
        {
            foreach (SdtContextDefault value in target.Defaults)
            {
                value.Create(ledger);
            }
        }
    }

    /// <summary>
    /// A document of <paramref name="actions"/> actions and <paramref name="links"/> context links to
    /// <paramref name="target"/>; with <paramref name="explicitLinks"/> each action assigns its own link, shadowing them.
    /// </summary>
    private static string Document(int actions, int links, bool explicitLinks, string target = Short)
    {
        var flat = new StringBuilder($$"""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "{{SdtContextCompositionTests.Time}}" """);
        for (int index = 0; index < links; index++)
        {
            string link = "ctx/link:" + index.ToString(CultureInfo.InvariantCulture);
            flat.Append(CultureInfo.InvariantCulture, $$""", "{{link}}|type": "problem", "{{link}}|meaning": "related", "{{link}}|target": "{{target}}" """);
        }

        for (int index = 0; index < actions; index++)
        {
            string action = "minimal_action.en.v1/minimal:" + index.ToString(CultureInfo.InvariantCulture);
            flat.Append(CultureInfo.InvariantCulture, $$""", "{{action}}/ism_transition/current_state|code": "532" """);
            if (explicitLinks)
            {
                flat.Append(CultureInfo.InvariantCulture, $$""", "{{action}}/_link:0|type": "t", "{{action}}/_link:0|meaning": "m", "{{action}}/_link:0|target": "ehr://q" """);
            }
        }

        return flat.Append('}').ToString();
    }

    /// <summary>The bytes this thread allocates resolving <paramref name="flat"/>'s context, staged beforehand and outside the measurement.</summary>
    private static long ResolveAllocation(string flat)
    {
        var options = new SdtFormatOptions { Clock = new CountingClock(ContextHarness.Now) };
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, ContextTemplates.Action, options);
        staged.IsSuccess.ShouldBeTrue();
        long before = GC.GetAllocatedBytesForCurrentThread();
        SdtContextResolver.Resolve(staged.Document, staged.Ledger);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Fact]
    public void GivenExplicitLinksOnManyActionsAndManyContextLinks_WhenResolved_ThenAllocationGrowsWithTheirSumNotTheirProduct()
    {
        ResolveAllocation(Document(4, 4, explicitLinks: true));
        long single = ResolveAllocation(Document(150, 150, explicitLinks: true));
        long doubled = ResolveAllocation(Document(300, 300, explicitLinks: true));

        // Linear growth doubles the allocation; rescanning every shadowed family per locatable would quadruple its product term.
        doubled.ShouldBeLessThan(single * 5 / 2);
    }

    [Fact]
    public void GivenExplicitLinksOnNActionsAndMContextLinks_WhenResolved_ThenWorkGrowsLinearlyWithBothAndIsExactlyBounded()
    {
        long[] work = [.. Enumerable.Range(1, 3).Select(step => Run(Document(step * 15, step * 15, explicitLinks: true)).Ledger!.Work)];

        (work[2] - work[1]).ShouldBe(work[1] - work[0]);
        string flat = Document(45, 45, explicitLinks: true);
        Run(flat, new SdtFormatOptions { MaxWorkUnits = (int)work[2] }).Issue.ShouldBeNull();
        Run(flat, new SdtFormatOptions { MaxWorkUnits = (int)work[2] - 1 }).Issue.ShouldNotBeNull().Code.ShouldBe("work-limit");
    }
}
