// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Ignixa.OpenEhr.Sdt.Examples;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using static Ignixa.OpenEhr.Sdt.Tests.Examples.ExampleOpt;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// The builder's rollback of a failed filler or choice costs what the failed branch planned, not what was planned before
/// it: the observations and actions planned earlier (whose times come from <c>ctx/time</c>) are not rescanned per failure.
/// </summary>
public class ExampleBuilderRollbackTests
{
    private const int Actions = 4_000;
    private const int Choices = 1_000;
    private const int Repeats = 25;

    [Fact]
    public void GivenManyActionsAndManyFailedValueChoices_WhenTheActionsComeFirst_ThenTheBuildCostsAboutWhatItCostsWithTheFailuresFirst()
    {
        // The same 4,000 actions and 25,000 failed value choices, charged the same work in either order. Rescanning the
        // actions planned so far on every failure made the actions-first order cost an extra actions x failures (about
        // 10^8 scanned owners, several times the build) that no limit charged; restoring the time owners does not depend
        // on how many precede the failure, so the order costs nothing. The builder runs alone, under limits past the
        // example caps, so the cross term is measurable. Timed as the fastest of several interleaved runs, after warm-up.
        WebTemplate failuresFirst = ActionsAndFailedChoices(actionsFirst: false);
        WebTemplate actionsFirst = ActionsAndFailedChoices(actionsFirst: true);
        (int fields, long work) = Build(failuresFirst);
        Build(actionsFirst).ShouldBe((fields, work));

        long fastestFailuresFirst = long.MaxValue;
        long fastestActionsFirst = long.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            fastestFailuresFirst = Math.Min(fastestFailuresFirst, Ticks(failuresFirst));
            fastestActionsFirst = Math.Min(fastestActionsFirst, Ticks(actionsFirst));
        }

        ((double)fastestActionsFirst / fastestFailuresFirst).ShouldBeLessThan(1.5, "the failures cost the same after the actions as before them");
    }

    private static (int Fields, long Work) Build(WebTemplate template)
    {
        var ledger = new SdtLedger(Unbounded());
        int fields = new ExampleBuilder(template, ledger, CancellationToken.None).Build().Count;
        return (fields, ledger.Work);
    }

    private static long Ticks(WebTemplate template)
    {
        var ledger = new SdtLedger(Unbounded());
        long start = Stopwatch.GetTimestamp();
        _ = new ExampleBuilder(template, ledger, CancellationToken.None).Build();
        return Stopwatch.GetTimestamp() - start;
    }

    private static SdtFormatOptions Unbounded() =>
        ExampleHarness.Options(options: new SdtFormatOptions { MaxNodes = int.MaxValue, MaxWorkUnits = int.MaxValue, MaxTextCharacters = long.MaxValue });

    /// <summary>
    /// A composition holding <see cref="Actions"/> required actions and an entry whose element must occur
    /// <see cref="Repeats"/> times, each trying <see cref="Choices"/> value choices with no example (a unitless quantity)
    /// before its count; the actions first or last.
    /// </summary>
    private static WebTemplate ActionsAndFailedChoices(bool actionsFirst)
    {
        string action = Root(
            "ACTION",
            "openEHR-EHR-ACTION.sdt_example.v1",
            Single("description", Complex("ITEM_TREE", "at0001", Multiple("items", Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1))), lower: 1), 1, 1),
            Term("at0000", "Action") + Term("at0001", "Tree") + Term("at0002", "Detail")).Replace(Occurrences(0, 1), Occurrences(Actions, null), StringComparison.Ordinal);
        string values = string.Concat(Enumerable.Repeat(UnitlessQuantity(), Choices)) + Complex("DV_COUNT", string.Empty, lower: 1);
        string entry = Entry(Complex("ELEMENT", "at0001", Single("value", values), Repeats, null), Term("at0000", "Entry") + Term("at0001", "Choice"));
        return WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(actionsFirst ? action + entry : entry + action)), new WebTemplateOptions { MaxNodes = 1_000_000 });
    }
}
