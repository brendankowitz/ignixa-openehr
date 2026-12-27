// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// M1-23 §3, blind intervals: the host's rubric source is opaque work the budget cannot charge by size, so generation
/// polls the elapsed time and the token as soon as each call returns. A source that outlasts the limit is
/// refused at <c>/</c> as soon as it returns, and is not asked again; a token canceled during a call is observed then.
/// </summary>
public class WebTemplateRubricDeadlineTests
{
    [Fact]
    public void GivenARubricSourceThatOutlastsTheLimit_WhenItReturns_ThenGenerationIsRefusedAndTheSourceIsNotAskedAgain()
    {
        var expired = false;
        var clock = new ScriptedClock(read => read == 1 || !expired ? 0 : ScriptedClock.Limit);
        var rubrics = new CallbackRubrics(() => expired = true);

        var refusal = Should.Throw<WebTemplateGenerationException>(() => Generate(clock, rubrics)).Issue;

        (refusal.Path, refusal.Code, refusal.Message).ShouldBe(("/", "work-limit", "The web template work limit was exceeded."));
        rubrics.Calls.ShouldBe(1);
    }

    [Fact]
    public void GivenATokenCanceledDuringARubricCall_WhenItReturns_ThenCancellationIsThrownAndTheSourceIsNotAskedAgain()
    {
        using var source = new CancellationTokenSource();
        var rubrics = new CallbackRubrics(source.Cancel);

        Should.Throw<OperationCanceledException>(() => Generate(ScriptedClock.Frozen(), rubrics, source.Token)).CancellationToken.ShouldBe(source.Token);
        rubrics.Calls.ShouldBe(1);
    }

    [Fact]
    public void GivenARubricSourceThatReturnsInTime_WhenGenerated_ThenEveryLookupIsMade()
    {
        var rubrics = new CallbackRubrics(() => { });

        Generate(ScriptedClock.Frozen(), rubrics);

        rubrics.Calls.ShouldBeGreaterThan(1);
    }

    private static WebTemplate Generate(ScriptedClock clock, IOpenEhrTermRubrics rubrics, CancellationToken cancellationToken = default) =>
        WebTemplateGenerator.Generate(
            OptFixtures.Load(OptFixtures.KdsLaborbericht),
            new WebTemplateOptions { WorkClock = clock, OpenEhrTermRubrics = rubrics, CancellationToken = cancellationToken });

    /// <summary>A rubric source that runs <paramref name="onCall"/> during every lookup and counts them.</summary>
    private sealed class CallbackRubrics(Action onCall) : IOpenEhrTermRubrics
    {
        public int Calls { get; private set; }

        public string? Rubric(string code, string language)
        {
            Calls++;
            onCall();
            return "rubric";
        }
    }
}
