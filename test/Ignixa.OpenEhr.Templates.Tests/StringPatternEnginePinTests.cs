// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Pins for the pattern matcher's engine choice (M1-F93, M1-F94). Every value is matched by the .NET interpreter under a
/// match timeout, on a span: the nonbacktracking engine only decides whether a pattern is supported.
/// </summary>
public class StringPatternEnginePinTests
{
    /// <summary>
    /// B1: a short pattern whose nested repeats backtrack exponentially. The nonbacktracking engine without a timeout
    /// spends seconds and gigabytes on a 4 Ki value and then accepts it; the timed interpreter stops at its match
    /// timeout, which validation reports as the typed work limit. The search space is exponential in the value, so the
    /// timeout is reached on any host; the test takes about the one-second match timeout.
    /// </summary>
    [Fact]
    public void GivenANestedRepeatThatBacktracksExponentially_WhenAFourKiValueIsValidated_ThenOnlyTheTypedWorkLimitIsReported()
    {
        const string Pattern = "(?:[ab]*a[ab]{30}){20}";
        var template = Fixtures.ParseXml(Template(Content(Branch(Pattern))));
        var composition = Root();
        composition.Content = [NamedSection(RandomAb(4096, seed: 1u))];

        var issue = TemplateValidator.Validate(composition, template).ShouldHaveSingleItem();

        issue.LimitReason.ShouldBe(TemplateValidationLimitReason.WorkBudgetExceeded);
        issue.Path.ShouldBe("/content[at0001]/name/value");
    }

    /// <summary>
    /// M1-F94: on .NET 10.0.16 the nonbacktracking engine given a finite match timeout reports no match for values these
    /// patterns match, without throwing. Each value is built to match (an <c>a</c> exactly <c>k</c> characters from the
    /// end), so validation must accept it.
    /// </summary>
    [Theory]
    [InlineData(300, 2048)]
    [InlineData(20, 65536)]
    public void GivenABoundedRepeatThatAFiniteTimeoutNonbacktrackingMatcherMisses_WhenAMatchingValueIsValidated_ThenItIsAccepted(int k, int length)
    {
        var template = Fixtures.ParseXml(Template(Content(Branch($"[ab]*a[ab]{{{k}}}"))));
        var value = RandomAb(length, seed: 7u).ToCharArray();
        value[length - k - 1] = 'a';
        var composition = Root();
        composition.Content = [NamedSection(new string(value))];

        TemplateValidator.Validate(composition, template).ShouldBeEmpty();
    }

    /// <summary>
    /// B2: the interpreter keeps the text of a match that times out on its cached runner when given a string, so a
    /// cached matcher would hold the submitted value. Matching a span leaves nothing behind: after a real timeout the
    /// value is collectable and the matcher stays cached. The injected compiler is the production matcher with a short
    /// timeout, so the test does not wait the production second.
    /// </summary>
    [Fact]
    public void GivenAMatchThatTimesOut_WhenItHasUnwound_ThenTheValueIsCollectableAndTheMatcherStaysCached()
    {
        const string Pattern = ".*a.*a.*a.*b";
        var compilations = 0;
        var cache = new StringPatternCache(compile: pattern =>
        {
            compilations++;
            return new Regex(@"\A(?:" + pattern + @")\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
        });
        var matcher = cache.Get(Pattern, new TemplateValidationWorkBudget(1), CancellationToken.None).ShouldNotBeNull();

        var value = TimeOut(cache, Pattern, matcher);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        value.IsAlive.ShouldBeFalse();
        cache.Get(Pattern, new TemplateValidationWorkBudget(1), CancellationToken.None).ShouldBeSameAs(matcher);
        compilations.ShouldBe(1);
    }

    // Kept out of the caller's frame so the value is unreachable once it returns, whatever the JIT does with locals.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference TimeOut(StringPatternCache cache, string pattern, StringPatternCache.Matcher matcher)
    {
        var value = new string('a', 200_000);
        Should.Throw<TemplateValidationWorkBudget.PatternLimitExceededException>(
            () => cache.IsMatch(pattern, matcher, value, new TemplateValidationWorkBudget(1), CancellationToken.None));
        return new WeakReference(value);
    }

    // A fixed xorshift sequence of a and b: the same value on every run and host.
    private static string RandomAb(int length, uint seed) =>
        string.Create(length, seed, static (span, state) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                span[index] = (state & 1) == 0 ? 'a' : 'b';
            }
        });

    private static string Content(string child) =>
        $"""
        <attributes xsi:type="C_MULTIPLE_ATTRIBUTE"><rm_attribute_name>content</rm_attribute_name>
          {Existence("0", "1")}
          <cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique>
            {Occurrences("1", "1").Replace("occurrences>", "interval>", StringComparison.Ordinal)}
          </cardinality>{child}
        </attributes>
        """;

    private static string Branch(string pattern) =>
        ComplexObject("SECTION", "at0001", Attribute("name", ComplexObject("DV_TEXT", "", Attribute("value",
            Primitive("STRING", "C_STRING", $"<pattern>{pattern}</pattern>")))))
        .Replace(Occurrences("0", "1"), Occurrences("1", "1"), StringComparison.Ordinal);

    private static Composition Root() => new()
    {
        ArchetypeNodeId = RootArchetypeId,
        ArchetypeDetails = new Archetyped
        {
            ArchetypeId = new ArchetypeId { Value = RootArchetypeId },
            TemplateId = new TemplateId { Value = "synthetic.en.v1" },
            RmVersion = "1.1.0",
        },
    };

    private static Section NamedSection(string name) => new() { ArchetypeNodeId = "at0001", Name = new DvText { Value = name } };
}
