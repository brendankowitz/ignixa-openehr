// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Examples;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;
using static Ignixa.OpenEhr.Sdt.Tests.Examples.ExampleOpt;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// The example's limits: each is the lesser of the example cap and the caller's option, accepted at exactly the measured
/// need and refused with its code one below; repeats are charged before they are expanded, so a hostile minimum is
/// refused without allocating per repeat.
/// </summary>
public class TemplateExampleLimitTests
{
    public static TheoryData<string, int, string> Limits() => new()
    {
        { nameof(SdtFormatOptions.MaxDepth), TemplateExampleGenerator.MaxDepth, "depth-limit" },
        { nameof(SdtFormatOptions.MaxNodes), TemplateExampleGenerator.MaxNodes, "node-limit" },
        { nameof(SdtFormatOptions.MaxTextCharacters), (int)TemplateExampleGenerator.MaxTextCharacters, "text-limit" },
        { nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits, "work-limit" },
        { nameof(SdtFormatOptions.MaxOutputBytes), TemplateExampleGenerator.MaxEncodedBytes, "output-limit" },
    };

    [Theory]
    [MemberData(nameof(Limits))]
    public void GivenTheMeasuredNeedOfALimit_WhenGeneratedAtItAndOneBelow_ThenItIsAcceptedThenRefusedWithItsCode(string limit, int cap, string code)
    {
        WebTemplate template = Template(OptFixtures.AllTypes);
        int need = Need(template, limit, cap);

        ExampleHarness.Generate(template, With(limit, need)).IsSuccess.ShouldBeTrue();
        SdtIssue refusal = ExampleHarness.Generate(template, With(limit, need - 1)).Refusal();

        refusal.ShouldBe(new SdtIssue("/", code, "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
        need.ShouldBeGreaterThan(1);
    }

    [Fact]
    public void GivenCallerLimitsAboveTheCaps_WhenCapped_ThenEachCapApplies()
    {
        var roomy = new SdtFormatOptions { MaxDepth = 256, MaxNodes = int.MaxValue, MaxTextCharacters = long.MaxValue, MaxWorkUnits = int.MaxValue, MaxOutputBytes = 0x7FFFFFC6 };

        SdtFormatOptions capped = TemplateExampleGenerator.Capped(roomy);

        (capped.MaxDepth, capped.MaxNodes, capped.MaxTextCharacters, capped.MaxWorkUnits, capped.MaxOutputBytes).ShouldBe((64, 10_000, 1024L * 1024, 1_000_000, 10 * 1024 * 1024));
    }

    [Fact]
    public void GivenCallerLimitsBelowTheCaps_WhenCapped_ThenTheCallersApply()
    {
        var tight = new SdtFormatOptions { MaxDepth = 3, MaxNodes = 4, MaxTextCharacters = 5, MaxWorkUnits = 6, MaxOutputBytes = 7 };

        SdtFormatOptions capped = TemplateExampleGenerator.Capped(tight);

        (capped.MaxDepth, capped.MaxNodes, capped.MaxTextCharacters, capped.MaxWorkUnits, capped.MaxOutputBytes).ShouldBe((3, 4, 5L, 6, 7));
    }

    [Fact]
    public void GivenAMinimumBeyondTheNodeCap_WhenGeneratedWithTheDefaultOptions_ThenNodeLimitThoughTheCallersLimitIsHigher()
    {
        WebTemplate template = Repeated(TemplateExampleGenerator.MaxNodes + 1);

        ExampleHarness.Generate(template, ExampleHarness.Options(options: new SdtFormatOptions { MaxNodes = 1_000_000 })).Refusal().Code.ShouldBe("node-limit");
    }

    [Fact]
    public void GivenTheDeepestNestingTheTemplateParserReads_WhenGenerated_ThenTheDepthCapAdmitsItAndOneLevelLessIsRefused()
    {
        // The template parser reads at most 64 nested constraint objects, so no OPT nests an example deeper than the cap.
        WebTemplate template = Nested(59);

        int need = Need(template, nameof(SdtFormatOptions.MaxDepth), TemplateExampleGenerator.MaxDepth);

        need.ShouldBe(TemplateExampleGenerator.MaxDepth);
        ExampleHarness.Generate(template, ExampleHarness.Options(options: new SdtFormatOptions { MaxDepth = 256 })).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void GivenHostileMinimaOfOneAndTwoMillionRepeats_WhenGenerated_ThenBothAreRefusedBeforeAnyRepeatIsAllocated()
    {
        WebTemplate million = Repeated(1_000_000);
        WebTemplate twoMillion = Repeated(2_000_000);
        ExampleHarness.Generate(million).Refusal().Code.ShouldBe("node-limit");

        long atMillion = Allocated(million);
        long atTwoMillion = Allocated(twoMillion);

        atMillion.ShouldBeLessThan(1024 * 1024);
        atTwoMillion.ShouldBeLessThan(atMillion + (64 * 1024));
    }

    /// <summary>The least value of <paramref name="limit"/> that generates the example (the generation is deterministic and monotone in its limits).</summary>
    private static int Need(WebTemplate template, string limit, int cap)
    {
        int low = 1;
        int high = cap;
        ExampleHarness.Generate(template, With(limit, high)).IsSuccess.ShouldBeTrue($"{limit} at its cap");
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (ExampleHarness.Generate(template, With(limit, middle)).IsSuccess)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    private static SdtFormatOptions With(string limit, int value) => ExampleHarness.Options(options: limit switch
    {
        nameof(SdtFormatOptions.MaxDepth) => new SdtFormatOptions { MaxDepth = value },
        nameof(SdtFormatOptions.MaxNodes) => new SdtFormatOptions { MaxNodes = value },
        nameof(SdtFormatOptions.MaxTextCharacters) => new SdtFormatOptions { MaxTextCharacters = value },
        nameof(SdtFormatOptions.MaxWorkUnits) => new SdtFormatOptions { MaxWorkUnits = value },
        _ => new SdtFormatOptions { MaxOutputBytes = value },
    });

    private static long Allocated(WebTemplate template)
    {
        SdtFormatOptions options = ExampleHarness.Options();
        long before = GC.GetAllocatedBytesForCurrentThread();
        SdtReadResult result = TemplateExampleGenerator.Generate(template, options, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        result.IsSuccess.ShouldBeFalse();
        return allocated;
    }

    /// <summary>An entry whose text element must occur <paramref name="minimum"/> times.</summary>
    private static WebTemplate Repeated(int minimum) =>
        ExampleOpt.Template(Entry(Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1), lower: minimum, upper: null), Term("at0000", "Entry") + Term("at0001", "Text")));

    /// <summary>An entry whose tree nests <paramref name="depth"/> required clusters around a required text element.</summary>
    private static WebTemplate Nested(int depth)
    {
        string items = Item("at0999", Complex("DV_TEXT", string.Empty, lower: 1));
        string terms = Term("at0000", "Entry") + Term("at0999", "Leaf");
        for (int level = depth; level >= 1; level--)
        {
            string code = "at" + level.ToString("0000", System.Globalization.CultureInfo.InvariantCulture);
            items = Complex("CLUSTER", code, Multiple("items", items), lower: 1, upper: 1);
            terms += Term(code, "C" + level.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return ExampleOpt.Template(Entry(items, terms), new WebTemplateOptions { MaxDepth = 256 });
    }
}
