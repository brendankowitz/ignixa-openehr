// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using static Ignixa.OpenEhr.Templates.TemplateValidationWorkBudget;
using static Ignixa.OpenEhr.Templates.Tests.WorkProbe;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Covers lazy pattern preparation, retained results, and whole-value matching.
/// </summary>
public class StringPatternCacheTests
{
    [Theory]
    [InlineData("coldLeft|coldRight", "coldRight", null)]
    [InlineData("[cold", "b", "unsupported-constraint")]
    [InlineData("(?=cold)cold", "cold", "unsupported-constraint")]
    public void GivenAnOptStringPattern_WhenCheckedForTheFirstTime_ThenTheMatcherIsPreparedOnDemand(
        string pattern, string value, string? issue)
    {
        var xml = SyntheticOpt.Template(SyntheticOpt.Attribute("test",
            SyntheticOpt.Primitive("STRING", "C_STRING", $"<pattern>{pattern}</pattern>")));
        var constraint = TemplateWalker.Single<CPrimitiveObject>(Fixtures.ParseXml(xml), "/test");
        var reads = new List<string>();

        (ConstraintValue.Check(value, constraint, NoWork, observeOptText: reads.Add)?.Code).ShouldBe(issue);
        reads.ShouldBe([pattern]);
        (ConstraintValue.Check(value, constraint, NoWork, observeOptText: reads.Add)?.Code).ShouldBe(issue);
        reads.ShouldBe([pattern]);
    }

    [Fact]
    public void GivenAValidPattern_WhenRequestedRepeatedly_ThenItIsCompiledOnceAndReused()
    {
        var compiled = 0;
        var cache = new StringPatternCache(pattern => { compiled++; return CreateInterpreter(pattern); });
        var constraint = Constraint("a+");

        var first = Get(cache, constraint);
        var again = Get(cache, constraint);

        first.ShouldNotBeNull();
        again.ShouldBeSameAs(first);
        compiled.ShouldBe(1);
    }

    [Fact]
    public void GivenUnsupportedSyntax_WhenRequestedRepeatedly_ThenTheOutcomeIsCachedAndNotRetried()
    {
        var attempts = 0;
        long allocated = 0;
        var cache = new StringPatternCache(_ =>
        {
            attempts++;
            allocated += 200;
            return null;
        }, entryBudgetBytes: 258, readAllocatedBytes: () => allocated);
        var constraint = Constraint("[");

        Get(cache, constraint).ShouldBeNull();
        Get(cache, constraint).ShouldBeNull();
        Get(cache, constraint).ShouldBeNull();

        attempts.ShouldBe(1);
    }

    [Fact]
    public void GivenEqualPatternTextOnTwoConstraints_WhenRequested_ThenTheyShareAnEntry()
    {
        var compiled = 0;
        var cache = new StringPatternCache(pattern => { compiled++; return CreateInterpreter(pattern); });

        var first = Get(cache, Constraint("a+"));
        var second = Get(cache, Constraint("a+"));

        second.ShouldBeSameAs(first);
        compiled.ShouldBe(1);
    }

    [Fact]
    public void GivenNinetyFiveDistinctLiteralKeys_WhenRequestedInRotation_ThenEachIsCompiledOnce()
    {
        var prepared = CreateInterpreter("word");
        var compiled = 0;
        var cache = new StringPatternCache(_ => { compiled++; return prepared; });
        var constraints = Enumerable.Range(0, 95).Select(i => Constraint($"word{i}")).ToArray();

        foreach (var constraint in constraints)
        {
            Get(cache, constraint).ShouldNotBeNull();
        }

        foreach (var constraint in constraints)
        {
            Get(cache, constraint).ShouldNotBeNull();
        }

        compiled.ShouldBe(95);
    }

    [Theory]
    [InlineData("a", "a", false, null)]
    [InlineData("a", "ba", false, "primitive")]
    [InlineData("a", "ab", false, "primitive")]
    [InlineData("a", "A", false, "primitive")]
    [InlineData("a|b", "b", false, null)]
    [InlineData("a|b", "ab", false, "primitive")]
    [InlineData("[", "[", false, "unsupported-constraint")]
    [InlineData("[", "[", true, "unsupported-constraint")]
    [InlineData("(?=a)a", "a", false, "unsupported-constraint")]
    [InlineData("a.*", "a.*", true, null)]
    [InlineData("a.*", "b", true, "primitive")]
    [InlineData("a", "a.*", false, "primitive")]
    public void GivenAStringPattern_WhenCheckingRepeatedly_ThenWholeStringCaseAndUnsupportedOutcomesAreStable(
        string pattern, string value, bool acceptPatternText, string? code)
    {
        var constraint = new CPrimitiveObject("STRING", null, new Interval<int>(1, true, 1, true), new CString(pattern, [], null, null));

        for (var i = 0; i < 3; i++)
        {
            (ConstraintValue.Check(value, constraint, NoWork, acceptPatternText)?.Code).ShouldBe(code);
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(64, 2)]
    [InlineData(65, 3)]
    public void GivenAStringPattern_WhenChecked_ThenTheWalkPaysForInputLength(int length, long expected)
    {
        var constraint = new CPrimitiveObject("STRING", null, new Interval<int>(1, true, 1, true), Constraint("a*"));
        var charges = new List<long>();

        var failure = ConstraintValue.Check(new string('a', length), constraint, charges.Add);

        failure.ShouldBeNull();
        charges.ShouldBe([expected]);
    }

    [Fact]
    public void GivenPatternWithOpenList_WhenChecking_ThenAnInvalidPatternIsStillUnsupported()
    {
        var constraint = new CPrimitiveObject("STRING", null, new Interval<int>(1, true, 1, true), new CString("[", ["x"], true, null));

        (ConstraintValue.Check("x", constraint, NoWork)?.Code).ShouldBe("unsupported-constraint");
    }

    [Fact]
    public void GivenBarePatternText_WhenCheckingCandidates_ThenItUsesTheSameSupportAndWholeValueRules()
    {
        var budget = new TemplateValidationWorkBudget(1);
        ConstraintValue.MatchStringPattern("a|b", "b", budget).ShouldBe(true);
        ConstraintValue.MatchStringPattern("a|b", "ab", budget).ShouldBe(false);
        ConstraintValue.MatchStringPattern("a)(b", "ab", budget).ShouldBeNull();
    }

    [Fact]
    public void GivenFixturePatterns_WhenCheckingBenignCandidates_ThenEachHasAMatchAndAMismatch()
    {
        var templates = Fixtures.Valid.Select(Fixtures.Parse)
            .Append(Fixtures.ParseFile(Path.Combine(AppContext.BaseDirectory, "kds-laborbericht", "KDS_Laborbericht.opt")));
        var patterns = templates.SelectMany(TemplateWalker.Walk)
            .SelectMany(entry => Patterns(entry.Node))
            // Pin the two simple letter patterns without taking a dependency on SDT test assets.
            .Concat(["[a-z]+", "[A-Z]+"])
            .ToHashSet(StringComparer.Ordinal);
        patterns.Count.ShouldBe(30);

        foreach (var pattern in patterns)
        {
            var positive = pattern switch
            {
                ".*" or "[a-z]+" => "abc",
                "[A-Z]+" => "ABC",
                _ => pattern.Split('|')[0]
                    .Replace("(-[a-zA-Z0-9_]+)*", string.Empty, StringComparison.Ordinal)
                    .Replace(@"\.", ".", StringComparison.Ordinal),
            };
            var negative = pattern == ".*" ? "abc\nabc" : "0";
            var budget = new TemplateValidationWorkBudget(1);

            ConstraintValue.MatchStringPattern(pattern, positive, budget).ShouldBe(true, pattern);
            ConstraintValue.MatchStringPattern(pattern, negative, budget).ShouldBe(false, pattern);
        }
    }

    [Theory]
    [InlineData(4096, null)]
    [InlineData(4097, "unsupported-constraint")]
    public void GivenAPatternAtTheLengthBoundary_WhenAValueReachesIt_ThenTheLengthLimitApplies(
        int length, string? issue)
    {
        var commentUnits = length - 5;
        var pattern = "(?#" + string.Concat(Enumerable.Repeat("\U0001F642", commentUnits / 2))
            + new string('x', commentUnits % 2) + ")a";
        var xml = SyntheticOpt.Template(SyntheticOpt.Attribute("test",
            SyntheticOpt.Primitive("STRING", "C_STRING", $"<pattern>{pattern}</pattern>")));
        var constraint = TemplateWalker.Single<CPrimitiveObject>(Fixtures.ParseXml(xml), "/test");

        (ConstraintValue.Check("a", constraint, NoWork)?.Code).ShouldBe(issue);
    }

    [Fact]
    public async Task GivenAFaultedCompilation_WhenAWaiterJoins_ThenBothSeeTheFaultAndTheKeyCanBeRetried()
    {
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var releaseOwner = new ManualResetEventSlim();
        var compiling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new ManualClock(() => waiting.TrySetResult());
        var attempts = 0;
        var cache = new StringPatternCache(pattern =>
        {
            if (Interlocked.Increment(ref attempts) != 1)
            {
                return CreateInterpreter(pattern);
            }

            compiling.TrySetResult();
            releaseOwner.Wait(watchdog.Token);
            // A genuine TimeoutException from the owner is not a timeout waiting for the flight.
            throw new TimeoutException("Injected compile fault.");
        });

        var owner = Start(() => Get(cache, Constraint("a")));
        try
        {
            await compiling.Task.WaitAsync(watchdog.Token);
            var waiter = Start(() => cache.Get("a", new TemplateValidationWorkBudget(1, clock), watchdog.Token));
            await waiting.Task.WaitAsync(watchdog.Token);
            releaseOwner.Set();

            await Should.ThrowAsync<TimeoutException>(() => owner);
            await Should.ThrowAsync<TimeoutException>(() => waiter);
        }
        finally
        {
            releaseOwner.Set();
        }

        Get(cache, Constraint("a")).ShouldNotBeNull();
        attempts.ShouldBe(2);
    }

    [Fact]
    public void GivenALargeCompilation_WhenItsWeightIsAdded_ThenItEvictsTheLeastRecentlyUsedResults()
    {
        var prepared = CreateInterpreter("word");
        long allocated = 0;
        var cache = new StringPatternCache(pattern =>
        {
            allocated += pattern == "d" ? 300 : 0;
            return prepared;
        }, cacheBudgetBytes: 900, readAllocatedBytes: () => allocated);
        var first = Get(cache, Constraint("a"));
        var second = Get(cache, Constraint("b"));
        var third = Get(cache, Constraint("c"));

        Get(cache, Constraint("a")).ShouldBeSameAs(first);
        var large = Get(cache, Constraint("d"));

        Get(cache, Constraint("a")).ShouldBeSameAs(first);
        Get(cache, Constraint("d")).ShouldBeSameAs(large);
        Get(cache, Constraint("b")).ShouldNotBeSameAs(second);
        Get(cache, Constraint("c")).ShouldNotBeSameAs(third);
    }

    [Fact]
    public void GivenZeroAllocationUnsupportedResults_WhenKeyWeightExceedsTheByteBudget_ThenTheOlderResultIsRetried()
    {
        var attempted = new List<string>();
        var cache = new StringPatternCache(pattern =>
        {
            attempted.Add(pattern);
            return null;
        }, cacheBudgetBytes: 600, readAllocatedBytes: static () => 0);
        var shortKey = Constraint("a");
        var longPattern = new string('b', 50);
        var longKey = Constraint(longPattern);

        Get(cache, shortKey).ShouldBeNull();
        Get(cache, longKey).ShouldBeNull();
        Get(cache, longKey).ShouldBeNull();
        Get(cache, shortKey).ShouldBeNull();

        attempted.ShouldBe(["a", longPattern, "a"]);
    }

    [Theory]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(65537)]
    public void GivenABenignRepeat_WhenMatchingAcrossTheValueLengthBoundary_ThenWholeValueSemanticsHold(int length)
    {
        var constraint = new CPrimitiveObject("STRING", null, new Interval<int>(1, true, 1, true),
            Constraint("a{1,16}b*"));
        var value = "aaa" + new string('b', length - 3);

        ConstraintValue.Check(value, constraint, NoWork).ShouldBeNull();
        ConstraintValue.Check(value[..^1] + "c", constraint, NoWork)?.Code.ShouldBe("primitive");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(65537)]
    public void GivenShortAndLongValues_WhenMatched_ThenBothUseTheSameTimedInterpreter(int length)
    {
        var cache = new StringPatternCache(match: (regex, value) =>
        {
            regex.Options.HasFlag(RegexOptions.NonBacktracking).ShouldBeFalse();
            regex.Options.HasFlag(RegexOptions.Compiled).ShouldBeFalse();
            regex.MatchTimeout.ShouldBe(TimeSpan.FromSeconds(1));
            return regex.IsMatch(value);
        });
        var budget = new TemplateValidationWorkBudget(1);
        var matchers = cache.Get(".*", budget, CancellationToken.None).ShouldNotBeNull();

        cache.IsMatch(".*", matchers, "\U0001F642" + new string('a', length - 2), budget, CancellationToken.None)
            .ShouldBeTrue();
    }

    [Theory]
    [InlineData(3)]
    [InlineData(65537)]
    public void GivenAnInjectedTimeout_WhenTheInterpreterMatches_ThenItThrowsOnlyTheTypedLimit(int length)
    {
        var cache = new StringPatternCache(match: (regex, value) =>
        {
            if (value[0] == 'a')
            {
                throw new RegexMatchTimeoutException();
            }

            return regex.IsMatch(value);
        });
        var budget = new TemplateValidationWorkBudget(1);
        var matchers = cache.Get("[ab]*", budget, CancellationToken.None).ShouldNotBeNull();

        var error = Should.Throw<PatternLimitExceededException>(() =>
            cache.IsMatch("[ab]*", matchers, new string('a', length), budget, CancellationToken.None));
        error.InnerException.ShouldBeNull();
        cache.Get("[ab]*", budget, CancellationToken.None).ShouldBeSameAs(matchers);
        cache.IsMatch("[ab]*", matchers, new string('b', length), budget, CancellationToken.None).ShouldBeTrue();
    }

    [Fact]
    public void GivenACachedInterpreter_WhenABenignValueGoesOutOfScope_ThenTheValueIsNotRetained()
    {
        var cache = new StringPatternCache();
        var budget = new TemplateValidationWorkBudget(1);
        var matcher = cache.Get("word", budget, CancellationToken.None).ShouldNotBeNull();
        var weak = MatchTransientValue(cache, matcher, budget);

        GC.Collect();

        weak.TryGetTarget(out _).ShouldBeFalse();
        cache.Get("word", budget, CancellationToken.None).ShouldBeSameAs(matcher);
    }

    [Fact]
    public void GivenAZeroAllocationShortMatch_WhenRepeatedAndSlow_ThenTheResultStaysCached()
    {
        var clock = new ManualClock();
        var prepared = CreateInterpreter("a");
        var cache = new StringPatternCache(_ => prepared, (regex, value) =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            return regex.IsMatch(value);
        }, entryBudgetBytes: 258, readAllocatedBytes: static () => 0);
        var budget = new TemplateValidationWorkBudget(1, clock);
        var matchers = cache.Get("a", budget, CancellationToken.None).ShouldNotBeNull();

        for (var i = 0; i < 20; i++)
        {
            cache.IsMatch("a", matchers, "a", budget, CancellationToken.None).ShouldBeTrue();
        }

        cache.Get("a", budget, CancellationToken.None).ShouldBeSameAs(matchers);
    }

    [Fact]
    public void GivenAMatchThatGrowsPastItsOwnLimit_WhenMatchedAgain_ThenBothResultsRemainValid()
    {
        long allocated = 0;
        var prepared = CreateInterpreter("a");
        var cache = new StringPatternCache(_ => prepared, (regex, value) =>
        {
            allocated += 200;
            return regex.IsMatch(value);
        }, cacheBudgetBytes: 600, entryBudgetBytes: 400, readAllocatedBytes: () => allocated);
        var budget = new TemplateValidationWorkBudget(1);
        var other = cache.Get("b", budget, CancellationToken.None);
        var first = cache.Get("a", budget, CancellationToken.None).ShouldNotBeNull();

        cache.IsMatch("a", first, "a", budget, CancellationToken.None).ShouldBeTrue();
        var second = cache.Get("a", budget, CancellationToken.None).ShouldNotBeNull();

        second.ShouldNotBeSameAs(first);
        cache.Get("b", budget, CancellationToken.None).ShouldBeSameAs(other);
        cache.IsMatch("a", first, "a", budget, CancellationToken.None).ShouldBeTrue();
        cache.Get("a", budget, CancellationToken.None).ShouldBeSameAs(second);
        cache.IsMatch("a", second, "b", budget, CancellationToken.None).ShouldBeFalse();
    }

    [Fact]
    public void GivenAMatchThatGrowsWithinItsOwnLimit_WhenTheCacheExceedsBudget_ThenTheOlderResultIsEvicted()
    {
        long allocated = 0;
        var prepared = CreateInterpreter("a");
        var cache = new StringPatternCache(_ => prepared, (regex, value) =>
        {
            allocated += 200;
            return regex.IsMatch(value);
        }, cacheBudgetBytes: 600, entryBudgetBytes: 500, readAllocatedBytes: () => allocated);
        var budget = new TemplateValidationWorkBudget(1);
        var older = cache.Get("b", budget, CancellationToken.None);
        var newer = cache.Get("a", budget, CancellationToken.None).ShouldNotBeNull();

        cache.IsMatch("a", newer, "a", budget, CancellationToken.None).ShouldBeTrue();

        cache.Get("a", budget, CancellationToken.None).ShouldBeSameAs(newer);
        cache.Get("b", budget, CancellationToken.None).ShouldNotBeSameAs(older);
    }

    [Theory]
    [InlineData(1000, 400)]
    [InlineData(400, 1000)]
    public void GivenACompilationTooHeavyToRetain_WhenRequestedAgain_ThenItRecompilesWithoutRefusing(
        int cacheBudgetBytes, int entryBudgetBytes)
    {
        long allocated = 0;
        var prepared = CreateInterpreter("a");
        var cache = new StringPatternCache(pattern =>
        {
            allocated += pattern == "a" ? 200 : 0;
            return prepared;
        }, cacheBudgetBytes: cacheBudgetBytes, entryBudgetBytes: entryBudgetBytes, readAllocatedBytes: () => allocated);
        var budget = new TemplateValidationWorkBudget(1);
        var other = cache.Get("b", budget, CancellationToken.None);

        var first = cache.Get("a", budget, CancellationToken.None).ShouldNotBeNull();
        var second = cache.Get("a", budget, CancellationToken.None).ShouldNotBeNull();

        second.ShouldNotBeSameAs(first);
        cache.IsMatch("a", first, "a", budget, CancellationToken.None).ShouldBeTrue();
        cache.Get("b", budget, CancellationToken.None).ShouldBeSameAs(other);
    }

    [Fact]
    public async Task GivenAnActiveMatch_WhenItsEntryIsEvictedAndRecompiled_ThenItCannotChargeTheReplacement()
    {
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var releaseMatch = new ManualResetEventSlim();
        using var allocated = new ThreadLocal<long>();
        var matching = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prepared = CreateInterpreter("a");
        var cache = new StringPatternCache(_ => prepared, (regex, value) =>
        {
            matching.TrySetResult();
            releaseMatch.Wait(watchdog.Token);
            allocated.Value += 200;
            return regex.IsMatch(value);
        }, cacheBudgetBytes: 400, entryBudgetBytes: 400, readAllocatedBytes: () => allocated.Value);
        var first = Get(cache, Constraint("a")).ShouldNotBeNull();
        var active = Start(() => cache.IsMatch("a", first, "a", new TemplateValidationWorkBudget(1), watchdog.Token));
        try
        {
            await matching.Task.WaitAsync(watchdog.Token);
            Get(cache, Constraint("b")).ShouldNotBeNull();
            var replacement = Get(cache, Constraint("a")).ShouldNotBeNull();
            replacement.ShouldNotBeSameAs(first);

            releaseMatch.Set();
            (await active).ShouldBeTrue();
            Get(cache, Constraint("a")).ShouldBeSameAs(replacement);
        }
        finally
        {
            releaseMatch.Set();
            await active;
        }
    }

    [Fact]
    public void GivenObserverDelay_WhenConstructionAndMatchingConsumeTenSeconds_ThenOnlyPatternWorkCounts()
    {
        var clock = new ManualClock();
        var cache = new StringPatternCache(pattern =>
        {
            clock.Advance(TimeSpan.FromSeconds(4));
            return CreateInterpreter(pattern);
        }, (regex, value) =>
        {
            clock.Advance(TimeSpan.FromSeconds(6));
            return regex.IsMatch(value);
        });
        var budget = new TemplateValidationWorkBudget(1, clock);

        var matchers = cache.Get("a", budget, CancellationToken.None, _ => clock.Advance(TimeSpan.FromMinutes(1)))
            .ShouldNotBeNull();
        Should.Throw<PatternLimitExceededException>(() => cache.IsMatch("a", matchers, "a", budget, CancellationToken.None));
    }

    [Fact]
    public async Task GivenEvictionDuringAFlight_WhenAWaiterCancels_ThenTheOwnerAndOtherWaiterStillShareTheResult()
    {
        // Only a deadlock watchdog; all ordering and measured durations below use gates and the fake clock.
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var callerToken = watchdog.Token;
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        using var releaseOwner = new ManualResetEventSlim();
        var compiling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelWaiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherWaiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelClock = new ManualClock(() => cancelWaiting.TrySetResult());
        var otherClock = new ManualClock(() => otherWaiting.TrySetResult());
        var cancelBudget = new TemplateValidationWorkBudget(1, cancelClock);
        var waitBudget = new TemplateValidationWorkBudget(1, otherClock);
        var compiled = 0;
        var prepared = CreateInterpreter("held");
        var cache = new StringPatternCache(pattern =>
        {
            if (pattern == "held")
            {
                Interlocked.Increment(ref compiled);
                compiling.TrySetResult();
                releaseOwner.Wait(callerToken);
            }

            return prepared;
        }, cacheBudgetBytes: 400, readAllocatedBytes: static () => 0);

        var owner = Start(() => Get(cache, Constraint("held")));
        try
        {
            await compiling.Task.WaitAsync(callerToken);
            var first = Get(cache, Constraint("first")).ShouldNotBeNull();
            Get(cache, Constraint("second")).ShouldNotBeNull();
            Get(cache, Constraint("first")).ShouldNotBeSameAs(first);

            var waiter = Start(() => cache.Get("held", cancelBudget, canceled.Token));
            var survivor = Start(() => cache.Get("held", waitBudget, callerToken));
            await Task.WhenAll(cancelWaiting.Task, otherWaiting.Task).WaitAsync(callerToken);
            await canceled.CancelAsync();
            var failure = await Should.ThrowAsync<OperationCanceledException>(async () => await waiter);
            failure.CancellationToken.ShouldBe(canceled.Token);
            otherClock.Advance(TimeSpan.FromSeconds(7));
            releaseOwner.Set();

            var result = (await owner).ShouldNotBeNull();
            (await survivor).ShouldBeSameAs(result);
            compiled.ShouldBe(1);
            await Should.ThrowAsync<PatternLimitExceededException>(() =>
            {
                _ = waitBudget.RunPattern(_ =>
                {
                    otherClock.Advance(TimeSpan.FromSeconds(3));
                    return true;
                }, callerToken);
                return Task.CompletedTask;
            });
        }
        finally
        {
            releaseOwner.Set();
            await owner;
        }
    }

    private static Task<T> Start<T>(Func<T> action) =>
        Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<string> MatchTransientValue(
        StringPatternCache cache, StringPatternCache.Matcher matcher, TemplateValidationWorkBudget budget)
    {
        var value = new string(['w', 'o', 'r', 'd']);
        cache.IsMatch("word", matcher, value, budget, CancellationToken.None).ShouldBeTrue();
        return new WeakReference<string>(value);
    }

    private static IEnumerable<string> Patterns(CObject node) => node switch
    {
        CPrimitiveObject { Item: CString { Pattern: { } text } } => [text],
        ArchetypeSlot slot => slot.Includes.Concat(slot.Excludes).Select(assertion => assertion.Expression)
            .OfType<ExprBinaryOperator>()
            .Select(expression => expression.RightOperand)
            .OfType<ExprLeaf>()
            .Select(leaf => leaf.ItemConstraint)
            .OfType<CString>()
            .Select(constraint => constraint.Pattern)
            .OfType<string>(),
        _ => [],
    };

    private static StringPatternCache.Matcher? Get(StringPatternCache cache, CString constraint) =>
        cache.Get(constraint.Pattern!, new TemplateValidationWorkBudget(1), CancellationToken.None);

    private static Regex CreateInterpreter(string pattern) =>
        new(@"\A(?:" + pattern + @")\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static CString Constraint(string pattern) => new(pattern, [], null, null);

    private sealed class ManualClock(Action? waitStarted = null) : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public void Advance(TimeSpan time) => Interlocked.Add(ref _ticks, time.Ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            waitStarted?.Invoke();
            return TimeProvider.System.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }
}
