// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// M1-23 §3: the web template budget's elapsed-time safety net. The start is read before the ontologies are indexed;
/// every charge (depth, nodes, work, text, zero units included) checks the token, and the first charge and every 64th
/// charge (calls 1, 64, 128, …) read the work clock. Expiry is the fixed <c>work-limit</c> at <c>/</c>; cancellation is never a refusal.
/// </summary>
public class WebTemplateDeadlineTests
{
    private static readonly Templates.OperationalTemplate Template = OptFixtures.Parse(Composition(
        Root("CLUSTER", ClusterId, Multiple("items", Element("at0001")), Term("at0000", "Inline cluster") + Term("at0001", "Text")),
        ontologies: Ontology(ClusterId, "en", [("at0001", "Text")])));

    private static readonly Dictionary<string, Action<WebTemplateGenerationContext>> ChargeKinds = new(StringComparer.Ordinal)
    {
        ["depth"] = context => context.EnterDepth(1, "/a"),
        ["nodes"] = context => context.ChargeNodes(0, "/a"),
        ["work"] = context => context.ChargeWork(0, "/a"),
        ["text"] = context => context.ChargeTextLength(0, "/a"),
        ["try-text"] = context => context.TryChargeTextLength(0),
    };

    public static TheoryData<string> Charges() => [.. ChargeKinds.Keys];

    [Theory]
    [MemberData(nameof(Charges))]
    public void GivenTheLimitReachedAfterTheContextsOwnCharges_WhenChargesOfAKindFollow_ThenTheSixtyFourthChargeIsThePollThatRefusesAtTheRoot(string kind)
    {
        int own = OptFixtures.Context(Template, Options(ScriptedClock.Frozen())).WorkUsed;
        var clock = new ScriptedClock(read => read <= 2 ? 0 : ScriptedClock.Limit);
        var context = OptFixtures.Context(Template, Options(clock));

        // The context's own charges index the ontology, one unit each; the first of them polled (the second read).
        for (var charge = own + 1; charge <= 63; charge++)
        {
            ChargeKinds[kind](context);
        }

        clock.Reads.ShouldBe(2);
        var refusal = Should.Throw<WebTemplateGenerationException>(() => ChargeKinds[kind](context)).Issue;
        (refusal.Path, refusal.Code, refusal.Message).ShouldBe(("/", "work-limit", "The web template work limit was exceeded."));
        own.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenAnElapsedTimeEqualToTheLimit_WhenTheContextIsCreated_ThenIndexingTheOntologiesIsRefused()
    {
        var clock = ScriptedClock.After(ScriptedClock.Limit);

        Should.Throw<WebTemplateGenerationException>(() => OptFixtures.Context(Template, Options(clock))).Issue.Code.ShouldBe("work-limit");
        clock.Reads.ShouldBe(2);
    }

    [Fact]
    public void GivenATokenCanceledBetweenPolls_WhenAZeroUnitChargeIsMade_ThenItThrowsTheTokensCancellation()
    {
        using var source = new CancellationTokenSource();
        var clock = ScriptedClock.Frozen();
        var context = OptFixtures.Context(Template, Options(clock) with { CancellationToken = source.Token });
        int reads = clock.Reads;

        source.Cancel();

        Should.Throw<OperationCanceledException>(() => context.ChargeWork(0, "/a")).CancellationToken.ShouldBe(source.Token);
        clock.Reads.ShouldBe(reads);
    }

    [Fact]
    public void GivenAnElapsedTimeEqualToTheLimitAfterTheFirstPoll_WhenTheContextPolls_ThenItIsRefusedWhateverTheChargeCount()
    {
        var clock = new ScriptedClock(read => read <= 2 ? 0 : ScriptedClock.Limit);
        var context = OptFixtures.Context(Template, Options(clock));

        Should.Throw<WebTemplateGenerationException>(context.Poll).Issue.Code.ShouldBe("work-limit");
        clock.Reads.ShouldBe(3);
    }

    private static WebTemplateOptions Options(ScriptedClock clock) => new() { WorkClock = clock };
}
