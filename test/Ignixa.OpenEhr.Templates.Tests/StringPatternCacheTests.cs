// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using static Ignixa.OpenEhr.Templates.Tests.WorkProbe;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Pins that each <c>C_STRING</c> constraint compiles its pattern once, whether the outcome is a usable
/// matcher or unsupported syntax, and that the whole-string, case and unsupported contracts are unchanged.
/// </summary>
public class StringPatternCacheTests
{
    [Theory]
    [InlineData("a|b", "b", null)]
    [InlineData("[", "b", "unsupported-constraint")]
    [InlineData("(?=a)a", "a", "unsupported-constraint")]
    public void GivenAnOptStringPattern_WhenCheckedForTheFirstTime_ThenTheMatcherIsAlreadyPrepared(
        string pattern, string value, string? issue)
    {
        var xml = SyntheticOpt.Template(SyntheticOpt.Attribute("test",
            SyntheticOpt.Primitive("STRING", "C_STRING", $"<pattern>{pattern}</pattern>")));
        var constraint = TemplateWalker.Single<CPrimitiveObject>(Fixtures.ParseXml(xml), "/test");
        var reads = new List<string>();

        (ConstraintValue.Check(value, constraint, NoWork, observeOptText: reads.Add)?.Code).ShouldBe(issue);
        reads.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAValidPattern_WhenRequestedRepeatedly_ThenItIsCompiledOnceAndReused()
    {
        var compiled = 0;
        var cache = new StringPatternCache(pattern => { compiled++; return new Regex(pattern); });
        var constraint = Constraint("a+");

        var first = cache.Get(constraint);
        var again = cache.Get(constraint);

        first.ShouldNotBeNull();
        again.ShouldBeSameAs(first);
        compiled.ShouldBe(1);
    }

    [Fact]
    public void GivenUnsupportedSyntax_WhenRequestedRepeatedly_ThenTheOutcomeIsCachedAndNotRetried()
    {
        var attempts = 0;
        var cache = new StringPatternCache(_ => { attempts++; return null; });
        var constraint = Constraint("[");

        cache.Get(constraint).ShouldBeNull();
        cache.Get(constraint).ShouldBeNull();
        cache.Get(constraint).ShouldBeNull();

        attempts.ShouldBe(1);
    }

    [Fact]
    public void GivenEqualPatternTextOnTwoConstraints_WhenRequested_ThenEachConstraintOwnsItsEntry()
    {
        var compiled = 0;
        var cache = new StringPatternCache(pattern => { compiled++; return new Regex(pattern); });

        var first = cache.Get(Constraint("a+"));
        var second = cache.Get(Constraint("a+"));

        second.ShouldNotBeSameAs(first);
        compiled.ShouldBe(2);
    }

    [Fact]
    public void GivenSimultaneousFirstRequests_WhenRequested_ThenOneCompilationIsSharedByEveryCaller()
    {
        const int callers = 8;
        var compiled = 0;
        var cache = new StringPatternCache(pattern => { Interlocked.Increment(ref compiled); return new Regex(pattern); });
        var constraint = Constraint("a+");
        var results = new Regex?[callers];
        using var start = new Barrier(callers);
        var threads = Enumerable.Range(0, callers).Select(index => new Thread(() =>
        {
            start.SignalAndWait();
            results[index] = cache.Get(constraint);
        })).ToArray();

        foreach (var thread in threads)
        {
            thread.Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        compiled.ShouldBe(1);
        results.ShouldAllBe(result => ReferenceEquals(result, results[0]));
        results[0].ShouldNotBeNull();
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
    public void GivenAnOptPattern_WhenGettingTheCachedMatcher_ThenMatchingDoesNotDependOnAWallClockTimeout()
    {
        var constraint = Constraint("a*");

        var matcher = ConstraintValue.GetStringMatcher(constraint).ShouldNotBeNull();

        ConstraintValue.GetStringMatcher(constraint).ShouldBeSameAs(matcher);
        matcher.Options.HasFlag(RegexOptions.NonBacktracking).ShouldBeTrue();
        matcher.MatchTimeout.ShouldBe(Regex.InfiniteMatchTimeout);
    }

    private static CString Constraint(string pattern) => new(pattern, [], null, null);
}
