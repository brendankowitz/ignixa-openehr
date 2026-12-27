// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// M1-23 §3: the ledger's elapsed-time safety net. Every charge, zero units included, checks the operation's token
/// first; the first charge and every 64th charge (calls 1, 64, 128, …) also read the work clock, and an elapsed time at or past
/// <see cref="SdtFormatOptions.MaxElapsedTime"/> refuses with the fixed <c>work-limit</c> at <c>/</c>. Cancellation is
/// never a refusal. Timestamps are scripted; nothing sleeps.
/// </summary>
public class SdtLedgerDeadlineTests
{
    private static readonly Dictionary<string, Action<SdtLedger>> ChargeKinds = new(StringComparer.Ordinal)
    {
        ["work"] = ledger => ledger.ChargeWork(0),
        ["key"] = ledger => ledger.ChargeKey(string.Empty),
        ["text"] = ledger => ledger.ChargeText(0),
        ["node"] = ledger => ledger.ChargeNode(),
        ["keys"] = ledger => ledger.ChargeKeys(0),
        ["leaf"] = ledger => ledger.ChargeLeaf(0),
    };

    public static TheoryData<string> Charges() => [.. ChargeKinds.Keys];

    [Fact]
    public void GivenAnElapsedTimeOneTickBelowTheLimit_WhenCharged_ThenNothingIsRefused()
    {
        var clock = ScriptedClock.After(ScriptedClock.Limit - 1);
        var ledger = Ledger(clock);

        for (var charge = 0; charge < 200; charge++)
        {
            ledger.ChargeWork(1);
        }

        // The start, then the first charge and the 64th, 128th and 192nd.
        clock.Reads.ShouldBe(5);
    }

    [Fact]
    public void GivenManyCharges_WhenCharged_ThenTheClockIsReadAtTheFirstCallAndEverySixtyFourthCall()
    {
        var call = 0;
        var polledAt = new List<int>();
        var clock = new ScriptedClock(read =>
        {
            if (read > 1)
            {
                polledAt.Add(call);
            }

            return 0;
        });
        var ledger = Ledger(clock);

        for (call = 1; call <= 200; call++)
        {
            ledger.ChargeWork(0);
        }

        polledAt.ShouldBe([1, 64, 128, 192]);
    }

    [Theory]
    [MemberData(nameof(Charges))]
    public void GivenAnElapsedTimeEqualToTheLimit_WhenTheFirstChargeOfAnyKindIsMade_ThenItIsRefusedWithWorkLimitAtTheRoot(string kind)
    {
        var ledger = Ledger(ScriptedClock.After(ScriptedClock.Limit));

        var refusal = Should.Throw<SdtRefusalException>(() => ChargeKinds[kind](ledger));

        refusal.Issue.ShouldBe(new SdtIssue("/", "work-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
        (ledger.Work, ledger.Text, ledger.Nodes, ledger.Keys, ledger.Leaves).ShouldBe((0L, 0L, 0, 0, 0));
    }

    [Fact]
    public void GivenTheLimitPassedJustAfterTheFirstPoll_WhenZeroUnitChargesFollow_ThenTheSixtyFourthChargeIsTheNextPollAndRefuses()
    {
        var clock = new ScriptedClock(read => read <= 2 ? 0 : ScriptedClock.Limit);
        var ledger = Ledger(clock);

        for (var charge = 1; charge <= 63; charge++)
        {
            ledger.ChargeWork(0);
        }

        clock.Reads.ShouldBe(2);
        Should.Throw<SdtRefusalException>(() => ledger.ChargeWork(0)).Issue.Code.ShouldBe("work-limit");
        clock.Reads.ShouldBe(3);
    }

    [Fact]
    public void GivenATokenCanceledBetweenPolls_WhenTheNextChargeIsNotAPoll_ThenItThrowsTheTokensCancellationWithoutReadingTheClock()
    {
        using var source = new CancellationTokenSource();
        var clock = ScriptedClock.Frozen();
        var ledger = Ledger(clock, source.Token);
        ledger.ChargeWork(1);

        source.Cancel();
        var canceled = Should.Throw<OperationCanceledException>(() => ledger.ChargeWork(0));

        canceled.CancellationToken.ShouldBe(source.Token);
        clock.Reads.ShouldBe(2);
        ledger.Work.ShouldBe(1);
    }

    [Fact]
    public void GivenTheTokenCanceledAndTheLimitPassedAtTheSamePoll_WhenCharged_ThenCancellationWinsOverExpiry()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var ledger = Ledger(ScriptedClock.After(ScriptedClock.Limit), source.Token);

        Should.Throw<OperationCanceledException>(() => ledger.ChargeWork(0)).CancellationToken.ShouldBe(source.Token);
    }

    [Fact]
    public void GivenAnOperationTokenAndAnOptionsToken_WhenTheOperationIsCanceled_ThenItsOwnTokenIsCarried()
    {
        using var options = new CancellationTokenSource();
        using var operation = new CancellationTokenSource();
        var ledger = new SdtLedger(new SdtFormatOptions { WorkClock = ScriptedClock.Frozen(), CancellationToken = options.Token }, operation.Token);

        operation.Cancel();
        options.Cancel();

        Should.Throw<OperationCanceledException>(() => ledger.ChargeWork(0)).CancellationToken.ShouldBe(operation.Token);
    }

    [Fact]
    public void GivenOnlyTheOptionsTokenCanceled_WhenCharged_ThenTheOptionsTokenIsCarried()
    {
        using var options = new CancellationTokenSource();
        using var operation = new CancellationTokenSource();
        var ledger = new SdtLedger(new SdtFormatOptions { WorkClock = ScriptedClock.Frozen(), CancellationToken = options.Token }, operation.Token);

        options.Cancel();

        Should.Throw<OperationCanceledException>(() => ledger.ChargeWork(0)).CancellationToken.ShouldBe(options.Token);
    }

    [Fact]
    public void GivenAnElapsedTimeEqualToTheLimit_WhenTheLedgerPollsBeforeSuccess_ThenItIsRefusedWhateverTheChargeCount()
    {
        var clock = new ScriptedClock(read => read <= 2 ? 0 : ScriptedClock.Limit);
        var ledger = Ledger(clock);
        ledger.ChargeWork(1);

        Should.Throw<SdtRefusalException>(ledger.Poll).Issue.Code.ShouldBe("work-limit");
        clock.Reads.ShouldBe(3);
    }

    private static SdtLedger Ledger(ScriptedClock clock, CancellationToken cancellationToken = default) =>
        new(new SdtFormatOptions { WorkClock = clock, CancellationToken = cancellationToken });
}
