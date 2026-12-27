// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Examples;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Ignixa.OpenEhr.Sdt.Tests.Examples;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// M1-23 §3 through the public operations: FLAT and STRUCTURED reads and writes, the required example and web template
/// generation. Each operation has one elapsed-time budget from its start, across all its phases. Reaching
/// <c>MaxElapsedTime</c> at any clock read, the last one included, refuses with the existing fixed <c>work-limit</c>
/// refusal at <c>/</c>; a canceled token throws <see cref="OperationCanceledException"/> carrying it, also when it is
/// canceled while a refusal is being raised. Timestamps are scripted; nothing sleeps.
/// </summary>
public class SdtOperationDeadlineTests
{
    private const string FormatRefusal = "/ work-limit Format limit exceeded.";
    private const string WebTemplateRefusal = "/ work-limit The web template work limit was exceeded.";

    private static readonly Lazy<(WebTemplate Template, string Flat, string Structured, Rm.Composition Example)> Fixture = new(() =>
    {
        WebTemplate template = CompositionHarness.Template(OptFixtures.AllTypes);
        Rm.Composition example = ExampleHarness.Generate(template).Example();
        return (template, CompositionHarness.WriteFlat(template, example), CompositionHarness.WriteStructured(template, example), example);
    });

    public static TheoryData<string> Operations() => ["flat-read", "structured-read", "flat-write", "structured-write", "example", "web-template"];

    [Theory]
    [MemberData(nameof(Operations))]
    public void GivenAnElapsedTimeOneTickBelowTheLimitAtEveryRead_WhenRun_ThenItSucceeds(string operation) =>
        Run(operation, ScriptedClock.After(ScriptedClock.Limit - 1)).ShouldBeNull();

    [Theory]
    [MemberData(nameof(Operations))]
    public void GivenAnElapsedTimeEqualToTheLimitAtTheFirstPoll_WhenRun_ThenItIsRefusedWithTheFixedWorkLimit(string operation) =>
        Run(operation, ScriptedClock.After(ScriptedClock.Limit)).ShouldBe(Expected(operation));

    [Theory]
    [MemberData(nameof(Operations))]
    public void GivenAClockReachingTheLimitOnlyAtItsLastRead_WhenRun_ThenTheOneBudgetOfAllPhasesRefusesIt(string operation)
    {
        int reads = Reads(operation);

        // Monotonic, one tick per read, so the limit is reached at the last read measured from the operation's start, and
        // never measured from a later read: a phase that restarted the budget would succeed.
        var clock = new ScriptedClock(read => read == 1 ? 0 : ScriptedClock.Limit - (reads - read));

        Run(operation, clock).ShouldBe(Expected(operation));
        clock.Reads.ShouldBe(reads);
        reads.ShouldBeGreaterThan(2);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void GivenATokenCanceledDuringTheLastClockRead_WhenRun_ThenItSucceedsBecauseThatReadWasTheFinalCheckBeforeSuccess(string operation)
    {
        int reads = Reads(operation);
        using var source = new CancellationTokenSource();

        Run(operation, CancelingAt(reads, source), source.Token).ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void GivenATokenCanceledAtAnyPoll_WhenTheNextChargeIsMade_ThenItThrowsTheTokensCancellationAndReadsTheClockNoMore(string operation)
    {
        int reads = Reads(operation);
        for (var cancelAt = 2; cancelAt < reads; cancelAt++)
        {
            using var source = new CancellationTokenSource();
            ScriptedClock clock = CancelingAt(cancelAt, source);

            Should.Throw<OperationCanceledException>(() => Run(operation, clock, source.Token)).CancellationToken.ShouldBe(source.Token);
            clock.Reads.ShouldBe(cancelAt);
        }
    }

    [Fact]
    public void GivenTheExamplesExplicitTokenCanceledAtAnyPoll_WhenTheNextChargeIsMade_ThenItThrowsThatTokensCancellationAndReadsTheClockNoMore()
    {
        WebTemplate template = Fixture.Value.Template;
        int reads = Reads("example");
        for (var cancelAt = 2; cancelAt < reads; cancelAt++)
        {
            using var source = new CancellationTokenSource();
            ScriptedClock clock = CancelingAt(cancelAt, source);
            SdtFormatOptions options = ExampleHarness.Options(options: new SdtFormatOptions { WorkClock = clock });

            Should.Throw<OperationCanceledException>(() => TemplateExampleGenerator.Generate(template, options, source.Token)).CancellationToken.ShouldBe(source.Token);
            clock.Reads.ShouldBe(cancelAt);
        }
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void GivenTheTokenCanceledAsThePollFindsTheLimitReached_WhenTheRefusalIsHandled_ThenCancellationIsThrownInstead(string operation)
    {
        int reads = Reads(operation);
        foreach (var expireAt in new[] { 2, reads })
        {
            using var source = new CancellationTokenSource();
            var clock = new ScriptedClock(read =>
            {
                if (read == expireAt)
                {
                    source.Cancel();
                }

                return read == expireAt ? ScriptedClock.Limit : 0;
            });

            Should.Throw<OperationCanceledException>(() => Run(operation, clock, source.Token)).CancellationToken.ShouldBe(source.Token);
        }
    }

    [Fact]
    public void GivenTheExamplesOptionsTokenCanceledButNotItsExplicitToken_WhenGenerated_ThenTheOptionsTokenIsCarried()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        SdtFormatOptions options = ExampleHarness.Options(options: new SdtFormatOptions { CancellationToken = source.Token });

        Should.Throw<OperationCanceledException>(() => TemplateExampleGenerator.Generate(Fixture.Value.Template, options, CancellationToken.None))
            .CancellationToken.ShouldBe(source.Token);
    }

    private static string Expected(string operation) => operation == "web-template" ? WebTemplateRefusal : FormatRefusal;

    /// <summary>A clock that never advances and cancels <paramref name="source"/> during its read <paramref name="cancelAt"/>.</summary>
    private static ScriptedClock CancelingAt(int cancelAt, CancellationTokenSource source) => new(read =>
    {
        if (read == cancelAt)
        {
            source.Cancel();
        }

        return 0;
    });

    /// <summary>The clock reads of <paramref name="operation"/> with a clock that never advances.</summary>
    private static int Reads(string operation)
    {
        var clock = ScriptedClock.Frozen();
        Run(operation, clock).ShouldBeNull();
        return clock.Reads;
    }

    /// <summary>Runs <paramref name="operation"/> on the fixture; <see langword="null"/> on success, else its refusal as <c>path code message</c>.</summary>
    private static string? Run(string operation, ScriptedClock clock, CancellationToken cancellationToken = default)
    {
        var (template, flat, structured, example) = Fixture.Value;
        var options = new SdtFormatOptions { WorkClock = clock, CancellationToken = cancellationToken };
        return operation switch
        {
            "flat-read" => Describe(CompositionHarness.ReadFlat(template, flat, options)),
            "structured-read" => Describe(CompositionHarness.ReadStructured(template, structured, options)),
            "flat-write" => Write(() => CompositionHarness.WriteFlat(template, example, options)),
            "structured-write" => Write(() => CompositionHarness.WriteStructured(template, example, options)),
            "example" => Describe(ExampleHarness.Generate(template, ExampleHarness.Options(options: options))),
            "web-template" => Generate(template.Source!, new WebTemplateOptions { WorkClock = clock, CancellationToken = cancellationToken }),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    private static string? Describe(SdtReadResult result) => result.IsSuccess ? null : Describe(result.Issues.ShouldHaveSingleItem());

    private static string Describe(SdtIssue issue)
    {
        issue.Kind.ShouldBe(SdtIssueKind.Limit);
        return $"{issue.Path} {issue.Code} {issue.Message}";
    }

    private static string? Write(Func<string> write)
    {
        try
        {
            write();
            return null;
        }
        catch (SdtWriteException refusal)
        {
            return Describe(refusal.Issue);
        }
    }

    private static string? Generate(Templates.OperationalTemplate template, WebTemplateOptions options)
    {
        try
        {
            WebTemplateGenerator.Generate(template, options);
            return null;
        }
        catch (WebTemplateGenerationException refusal)
        {
            return $"{refusal.Issue.Path} {refusal.Issue.Code} {refusal.Issue.Message}";
        }
    }
}
