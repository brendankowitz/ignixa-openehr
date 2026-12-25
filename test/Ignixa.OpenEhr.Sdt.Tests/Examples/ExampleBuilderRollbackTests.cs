// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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
    private const int Actions = 100;
    private const int Choices = 20;
    private const int Repeats = 5;

    // Each failed value choice is one rollback of the element occurrence that tried it.
    private const int Rollbacks = Choices * Repeats;

    [Fact]
    public void GivenManyActionsAndManyFailedValueChoices_WhenTheActionsComeFirst_ThenEachRollbackExaminesLogarithmicallyManyOwners()
    {
        // The same actions and failed value choices, in either order, plan the same fields and are charged the same work.
        // Each rollback finds the first time owner at or past its mark by halving, so the owners it examines are about
        // log2(actions) per rollback, whatever the order; a rescan of every earlier owner (RemoveAll) examined all of them
        // each time, actions x rollbacks, doubling with the actions. After the failures, no owner precedes a rollback, so
        // none is examined; doubling the actions adds about one probe per rollback, not another batch of actions.
        Outcome failuresFirst = Build(Actions, actionsFirst: false);
        Outcome actionsFirst = Build(Actions, actionsFirst: true);
        Outcome doubled = Build(2 * Actions, actionsFirst: true);

        (actionsFirst.Fields, actionsFirst.Work).ShouldBe((failuresFirst.Fields, failuresFirst.Work));
        failuresFirst.Examined.ShouldBe(0, "no owner precedes the failures, so none is examined");
        actionsFirst.Examined.ShouldBeGreaterThan(0, "the probe counts the owners the rollbacks examine");
        actionsFirst.Examined.ShouldBeLessThanOrEqualTo(Rollbacks * (Log2Ceiling(Actions + 1) + 1), "a rollback halves the owners, it does not scan them");
        (doubled.Examined - actionsFirst.Examined).ShouldBeLessThanOrEqualTo(Rollbacks, "twice the owners costs one more halving per rollback, not Actions x Rollbacks more");
    }

    private static int Log2Ceiling(int value) => (int)Math.Ceiling(Math.Log2(value));

    private static Outcome Build(int actions, bool actionsFirst)
    {
        var ledger = new SdtLedger(Unbounded());
        var builder = new ExampleBuilder(ActionsAndFailedChoices(actions, actionsFirst), ledger, CancellationToken.None);
        int fields = builder.Build().Count;
        return new Outcome(fields, ledger.Work, builder.RollbackOwnersExamined);
    }

    private static SdtFormatOptions Unbounded() =>
        ExampleHarness.Options(options: new SdtFormatOptions { MaxNodes = int.MaxValue, MaxWorkUnits = int.MaxValue, MaxTextCharacters = long.MaxValue });

    /// <summary>
    /// A composition holding <paramref name="actions"/> required actions and an entry whose element must occur
    /// <see cref="Repeats"/> times, each trying <see cref="Choices"/> value choices with no example (a unitless quantity)
    /// before its count; the actions first or last.
    /// </summary>
    private static WebTemplate ActionsAndFailedChoices(int actions, bool actionsFirst)
    {
        string action = Root(
            "ACTION",
            "openEHR-EHR-ACTION.sdt_example.v1",
            Single("description", Complex("ITEM_TREE", "at0001", Multiple("items", Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1))), lower: 1), 1, 1),
            Term("at0000", "Action") + Term("at0001", "Tree") + Term("at0002", "Detail")).Replace(Occurrences(0, 1), Occurrences(actions, null), StringComparison.Ordinal);
        string values = string.Concat(Enumerable.Repeat(UnitlessQuantity(), Choices)) + Complex("DV_COUNT", string.Empty, lower: 1);
        string entry = Entry(Complex("ELEMENT", "at0001", Single("value", values), Repeats, null), Term("at0000", "Entry") + Term("at0001", "Choice"));
        return WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(actionsFirst ? action + entry : entry + action)), new WebTemplateOptions { MaxNodes = 1_000_000 });
    }

            private readonly record struct Outcome(int Fields, long Work, long Examined);
}
