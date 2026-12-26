// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;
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

    [Fact]
    public void GivenAnOccurrenceOfManyChildren_WhenGeneratedUnderAWorkCapBelowItsWidth_ThenItIsRefusedBeforeItsPlanIsAllocated()
    {
        WebTemplate wide = Wide(4_000);
        WebTemplate wider = Wide(8_000);
        SdtFormatOptions tiny = With(nameof(SdtFormatOptions.MaxWorkUnits), 2_000);

        long atWide = Allocated(wide, tiny, "work-limit");
        long atWider = Allocated(wider, tiny, "work-limit");

        atWider.ShouldBeLessThan(atWide + (16 * 1024));
    }

    [Fact]
    public void GivenAnOccurrenceOfManyChildren_WhenGeneratedAtItsWorkNeedAndOneBelow_ThenItIsAcceptedThenRefused()
    {
        WebTemplate wide = Wide(4_000);

        int need = Need(wide, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        need.ShouldBeGreaterThan(4_000);
        ExampleHarness.Generate(wide, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenAGroupOfNamesEveryOneOfWhichFailsAsAFiller_WhenItsWorkNeedIsMeasuredAtTwiceTheWidth_ThenItGrowsWithTheSquareOfTheRescans()
    {
        // Each failed name is excluded and the occurrence planned again: every replan clears and rescans the occurrence's
        // children and scans the group past the names already excluded, so the work is quadratic in the width.
        WebTemplate narrow = FailingNames(100);
        WebTemplate wide = FailingNames(200);
        ExampleHarness.Generate(wide).Refusal().Code.ShouldBe("unsatisfiable-constraint");

        int atNarrow = RefusalNeed(narrow);
        int atWide = RefusalNeed(wide);

        atWide.ShouldBeGreaterThan(3 * atNarrow);
        ExampleHarness.Generate(wide, With(nameof(SdtFormatOptions.MaxWorkUnits), atWide - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenACodeListWhoseDefaultIsItsLastCode_WhenItsWorkNeedIsMeasured_ThenEveryEntryScannedForTheDefaultIsCharged()
    {
        int few = Need(DefaultLast(2), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        int many = Need(DefaultLast(2_002), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        (many - few).ShouldBeGreaterThanOrEqualTo(2_000);
    }

    [Theory]
    [InlineData("DV_DATE")]
    [InlineData("DV_TIME")]
    [InlineData("DV_DATE_TIME")]
    public void GivenATemporalPatternLongerThanItsGrammar_WhenGenerated_ThenItIsRefusedBeforeAnyAllocationProportionalToIt(string rmType)
    {
        // The pattern is upper-cased and split only after its length is checked against the grammar's longest pattern.
        long atMillion = Allocated(LongPattern(rmType, 1_000_000), ExampleHarness.Options(), "unsatisfiable-constraint");
        long atTwoMillion = Allocated(LongPattern(rmType, 2_000_000), ExampleHarness.Options(), "unsatisfiable-constraint");

        atMillion.ShouldBeLessThan(1024 * 1024);
        atTwoMillion.ShouldBeLessThan(atMillion + (64 * 1024));
    }

    [Theory]
    [InlineData("DV_TIME", "10:00:00.")]
    [InlineData("DV_DATE_TIME", "2020-01-01T00:00:00.")]
    public void GivenATemporalRangeBoundLongerThanAnyReadableBound_WhenGenerated_ThenItIsRefusedBeforeAnyAllocationProportionalToIt(string rmType, string prefix)
    {
        // The OPT parser admits any number of fractional digits; the bound is read for its zone and parsed only after its length is checked against the longest bound read.
        long atMillion = Allocated(LongBound(rmType, prefix, 1_000_000), ExampleHarness.Options(), "unsatisfiable-constraint");
        long atTwoMillion = Allocated(LongBound(rmType, prefix, 2_000_000), ExampleHarness.Options(), "unsatisfiable-constraint");

        atMillion.ShouldBeLessThan(1024 * 1024);
        atTwoMillion.ShouldBeLessThan(atMillion + (64 * 1024));
    }

    [Fact]
    public void GivenADurationRangeWhoseLongLowerBoundIsZero_WhenItsWorkNeedIsMeasured_ThenEveryCharacterScannedIsCharged()
    {
        // A lower bound above zero is the example; to tell, its digits are scanned, which costs work by their length.
        int shorter = Need(ZeroDurationLower(64 * 1024), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate longer = ZeroDurationLower(128 * 1024);
        int need = Need(longer, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        (need - shorter).ShouldBeGreaterThanOrEqualTo(64);
        ExampleHarness.Generate(longer, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenALongCompositionLanguage_WhenEachRepeatOfACodedValueLooksUpItsLabel_ThenEveryLookupIsChargedByTheLanguagesLength()
    {
        // Each repeat looks its code's label up by the composition's language, a key hashed and compared by its length.
        const int Length = 64 * 1024;
        string language = new('e', Length);
        ImmutableArray<SdtTerminologyRow> rows = [.. ExampleHarness.Rows, new("composition category", language, "433", "event")];
        int shortEight = Need(LabelledRepeats("en", 8), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        int shortSixteen = Need(LabelledRepeats("en", 16), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        int longEight = Need(LabelledRepeats(language, 8), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits, rows);
        WebTemplate many = LabelledRepeats(language, 16);
        int longSixteen = Need(many, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits, rows);

        ((longSixteen - longEight) - (shortSixteen - shortEight)).ShouldBeGreaterThanOrEqualTo(8 * ((Length / 1024) - 1));
        ExampleHarness.Generate(many, With(nameof(SdtFormatOptions.MaxWorkUnits), longSixteen - 1, rows)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenALongUnknownValueTypeBeforeAKnownOne_WhenEachRepeatDispatchesOnIt_ThenEveryDispatchIsChargedByTheTypeNamesLength()
    {
        // Each repeat's value tries the unknown type first: dispatching on its name hashes it whole before it is refused.
        const int Length = 64 * 1024;
        string longType = new('X', Length);
        int shortEight = Need(UnknownThenText("XX_UNKNOWN", 8), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        int shortSixteen = Need(UnknownThenText("XX_UNKNOWN", 16), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        int longEight = Need(UnknownThenText(longType, 8), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate many = UnknownThenText(longType, 16);
        int longSixteen = Need(many, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        ((longSixteen - longEight) - (shortSixteen - shortEight)).ShouldBeGreaterThanOrEqualTo(8 * ((Length / 1024) - 1));
        ExampleHarness.Generate(many, With(nameof(SdtFormatOptions.MaxWorkUnits), longSixteen - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenAStructureWhoseTypeNameIsPaddedWithWhitespace_WhenEachRepeatResolvesIt_ThenEveryResolutionIsChargedByTheNamesLength()
    {
        // The registry ignores whitespace in a type name, so a padded CLUSTER is a cluster: resolving it scans and hashes
        // the whole name, at every rule that asks what the cluster is.
        const int Length = 64 * 1024;
        int shortEight = Need(PaddedClusters(0, 8), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        int shortSixteen = Need(PaddedClusters(0, 16), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        int longEight = Need(PaddedClusters(Length, 8), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate many = PaddedClusters(Length, 16);
        int longSixteen = Need(many, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        ((longSixteen - longEight) - (shortSixteen - shortEight)).ShouldBeGreaterThanOrEqualTo(8 * (Length / 1024));
        ExampleHarness.Generate(many, With(nameof(SdtFormatOptions.MaxWorkUnits), longSixteen - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenAnOrdinalWithALongCode_WhenItsTextNeedIsMeasured_ThenItsCodeIsChargedAsItsLabelIs()
    {
        // The ordinal's code is queued for reading with its label: planning charges both as text before queueing them, then
        // reading charges the code again.
        const int Length = 64 * 1024;
        int shorter = Need(LongOrdinalCode(Length), nameof(SdtFormatOptions.MaxTextCharacters), (int)TemplateExampleGenerator.MaxTextCharacters);
        WebTemplate longer = LongOrdinalCode(2 * Length);
        int need = Need(longer, nameof(SdtFormatOptions.MaxTextCharacters), (int)TemplateExampleGenerator.MaxTextCharacters);

        (need - shorter).ShouldBeGreaterThanOrEqualTo(2 * Length);
        ExampleHarness.Generate(longer, With(nameof(SdtFormatOptions.MaxTextCharacters), need - 1)).Refusal().Code.ShouldBe("text-limit");
    }

    [Fact]
    public void GivenAnOrdinalWithLongCodesItNeverWrites_WhenItsWorkNeedIsMeasured_ThenIndexingEveryRowsCodeIsChargedByItsLength()
    {
        // Reading the written ordinal looks its code up in an index of every row's code, built once: hashing each code,
        // the long ones never written included, costs work by its length.
        const int Length = 64 * 1024;
        int few = Need(LongOrdinalRows(8, Length), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate many = LongOrdinalRows(16, Length);
        int need = Need(many, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        (need - few).ShouldBeGreaterThanOrEqualTo(8 * (Length / 1024));
        ExampleHarness.Generate(many, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenRowsInALanguageOfTheCompositionsLengthThatDiffersAtItsEnd_WhenAnUnlistedGroupIsChosen_ThenEveryLanguageComparedIsCharged()
    {
        // The caller's rows are not length-bounded: choosing the category from them compares every row's language with
        // the composition's, which reads a near miss of the same length whole and one a character longer not at all.
        // Both kinds are indexed alike, so the difference is the comparisons.
        const int Length = 64 * 1024;
        string language = new('e', Length);
        WebTemplate template = LabelledRepeats(language, 1);
        int far = Need(template, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits, OtherLanguageRows(language, 16, near: false));
        ImmutableArray<SdtTerminologyRow> near = OtherLanguageRows(language, 16, near: true);
        int need = Need(template, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits, near);

        (need - far).ShouldBeGreaterThanOrEqualTo(16 * ((Length / 1024) - 1));
        ExampleHarness.Generate(template, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1, near)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenRowsOfAnUnlistedGroupWithLongCodes_WhenTheOrdinallyFirstCodeIsChosen_ThenEveryCodeReadIsCharged()
    {
        // Finding the ordinally first code of the category's rows reads each long code beyond indexing it: it is looked up,
        // and once compared with the first so far. Sorting them read them uncharged.
        const int Length = 64 * 1024;
        WebTemplate template = Repeated(1);
        int few = Need(template, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits, LongCodeRows(8, Length));
        ImmutableArray<SdtTerminologyRow> many = LongCodeRows(16, Length);
        int need = Need(template, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits, many);

        (need - few).ShouldBeGreaterThanOrEqualTo(8 * 2 * (Length / 1024));
        ExampleHarness.Generate(template, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1, many)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenAnEmptyLocatableWithALongCodedName_WhenItsTextNeedIsMeasured_ThenItsCodeIsChargedAsItsNameIs()
    {
        // A locatable none of whose children is required is written with its own coded name: its code is queued with its
        // text, so planning charges both before queueing them, then reading charges the code again.
        const int Length = 64 * 1024;
        int shorter = Need(LongCodedName(Length), nameof(SdtFormatOptions.MaxTextCharacters), (int)TemplateExampleGenerator.MaxTextCharacters);
        WebTemplate longer = LongCodedName(2 * Length);
        int need = Need(longer, nameof(SdtFormatOptions.MaxTextCharacters), (int)TemplateExampleGenerator.MaxTextCharacters);

        (need - shorter).ShouldBeGreaterThanOrEqualTo(2 * Length);
        ExampleHarness.Generate(longer, With(nameof(SdtFormatOptions.MaxTextCharacters), need - 1)).Refusal().Code.ShouldBe("text-limit");
    }

    [Fact]
    public void GivenARepeatedValueWhoseConstraintHasManyAttributesBeforeItsValue_WhenItsWorkNeedIsMeasured_ThenEveryAttributeScannedIsCharged()
    {
        // Each repeat finds its date time's value constraint by scanning the attributes listed before it: once per repeat,
        // so the scan is paid for per attribute, not only per repeat.
        int few = Need(AttributesBeforeValue(8, 8), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate many = AttributesBeforeValue(40, 8);
        int need = Need(many, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        (need - few).ShouldBeGreaterThanOrEqualTo(8 * 32);
        ExampleHarness.Generate(many, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenALongAssumedDateTime_WhenItsWorkNeedIsMeasured_ThenCheckingItAgainstItsConstraintIsChargedByItsLength()
    {
        // The validator's check reads the whole assumed value (any number of fractional digits) and charges by its length.
        int shorter = Need(LongAssumedDateTime(64 * 1024), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate longer = LongAssumedDateTime(128 * 1024);
        int need = Need(longer, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        (need - shorter).ShouldBeGreaterThanOrEqualTo(64 * 1024 / 64);
        ExampleHarness.Generate(longer, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenATextDefaultComparedWithLongListedTextsOfItsLength_WhenItsWorkNeedIsMeasured_ThenEveryCharacterComparedIsCharged()
    {
        // The default is listed nowhere, so it is compared with every listed text, each as long as it is and differing
        // only at its end: the work grows with the characters compared, not only with the entries.
        const int Length = 64 * 1024;
        int few = Need(UnlistedTextDefault(8, Length), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate many = UnlistedTextDefault(16, Length);
        int need = Need(many, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        (need - few).ShouldBeGreaterThanOrEqualTo(8 * (Length / 1024));
        ExampleHarness.Generate(many, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenACodedDefaultComparedWithLongListedCodesOfItsLength_WhenItsWorkNeedIsMeasured_ThenEveryCharacterComparedIsCharged()
    {
        // The default is the last of codes of one length that differ only at their end: finding it compares every code.
        const int Length = 64 * 1024;
        int few = Need(LongCodesDefaultLast(8, Length), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate many = LongCodesDefaultLast(16, Length);
        int need = Need(many, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        (need - few).ShouldBeGreaterThanOrEqualTo(8 * (Length / 1024));
        ExampleHarness.Generate(many, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenAnAssumedQuantityComparedWithLongUnitsOfItsLength_WhenItsWorkNeedIsMeasured_ThenEveryCharacterComparedIsCharged()
    {
        // The assumed units are no row's, so they are compared with every row's units, each as long and differing only at
        // its end: the work grows with the characters compared, not only with the rows.
        const int Length = 64 * 1024;
        int few = Need(UnlistedQuantityUnits(8, Length), nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);
        WebTemplate many = UnlistedQuantityUnits(16, Length);
        int need = Need(many, nameof(SdtFormatOptions.MaxWorkUnits), TemplateExampleGenerator.MaxWorkUnits);

        (need - few).ShouldBeGreaterThanOrEqualTo(8 * (Length / 1024));
        ExampleHarness.Generate(many, With(nameof(SdtFormatOptions.MaxWorkUnits), need - 1)).Refusal().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenOneLargeValue_WhenGeneratedUnderASmallEncodedCap_ThenItIsRefusedBeforeTheEncodedBufferGrowsToTheValue()
    {
        SdtFormatOptions small = With(nameof(SdtFormatOptions.MaxOutputBytes), 4_096);

        long atLarge = Allocated(LongText(200_000), small, "output-limit");
        long atLarger = Allocated(LongText(400_000), small, "output-limit");

        atLarge.ShouldBeLessThan(128 * 1024);
        atLarger.ShouldBeLessThan(atLarge + (16 * 1024));
    }

    [Fact]
    public void GivenOneLargeValue_WhenGeneratedAtItsEncodedNeedAndOneBelow_ThenItIsAcceptedThenRefused()
    {
        WebTemplate template = LongText(200_000);

        int need = Need(template, nameof(SdtFormatOptions.MaxOutputBytes), TemplateExampleGenerator.MaxEncodedBytes);

        need.ShouldBeGreaterThan(200_000);
        ExampleHarness.Generate(template, With(nameof(SdtFormatOptions.MaxOutputBytes), need - 1)).Refusal().Code.ShouldBe("output-limit");
    }

    [Theory]
    [InlineData("é", "&#233;", 6, 1_024)]
    [InlineData("é", "&#233;", 6, 8_192)]
    [InlineData("\t", "&#9;", 2, 1_024)]
    [InlineData("\t", "&#9;", 2, 8_192)]
    [InlineData("<", "&lt;", 6, 1_024)]
    public void GivenOneLargeEscapedValue_WhenGeneratedAtItsEncodedNeedAndOneBelow_ThenTheNeedIsExactlyItsEscapedBytes(string character, string xml, int escapedBytes, int length)
    {
        // The same value in plain ASCII needs one byte a character fewer per escaped character than its escape: the need of
        // the escaped value is exactly its encoded size, not inflated by the room the JSON writer reserves for escaping.
        int plain = Need(LongText(new string('a', length), new string('a', length)), nameof(SdtFormatOptions.MaxOutputBytes), TemplateExampleGenerator.MaxEncodedBytes);
        WebTemplate escaped = LongText(string.Concat(Enumerable.Repeat(xml, length)), new string(character[0], length));

        int need = Need(escaped, nameof(SdtFormatOptions.MaxOutputBytes), TemplateExampleGenerator.MaxEncodedBytes);

        need.ShouldBe(plain + (length * (escapedBytes - 1)));
        ExampleHarness.Generate(escaped, With(nameof(SdtFormatOptions.MaxOutputBytes), need - 1)).Refusal().Code.ShouldBe("output-limit");
    }

    /// <summary>The least value of <paramref name="limit"/> that generates the example (the generation is deterministic and monotone in its limits).</summary>
    private static int Need(WebTemplate template, string limit, int cap, ImmutableArray<SdtTerminologyRow>? rows = null)
    {
        int low = 1;
        int high = cap;
        ExampleHarness.Generate(template, With(limit, high, rows)).IsSuccess.ShouldBeTrue($"{limit} at its cap");
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (ExampleHarness.Generate(template, With(limit, middle, rows)).IsSuccess)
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

    /// <summary>The least work budget under which generating <paramref name="template"/> is refused for a reason other than work.</summary>
    private static int RefusalNeed(WebTemplate template)
    {
        int low = 1;
        int high = TemplateExampleGenerator.MaxWorkUnits;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (ExampleHarness.Generate(template, With(nameof(SdtFormatOptions.MaxWorkUnits), middle)).Refusal().Code != "work-limit")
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

    private static SdtFormatOptions With(string limit, int value, ImmutableArray<SdtTerminologyRow>? rows = null) => ExampleHarness.Options(rows, limit switch
    {
        nameof(SdtFormatOptions.MaxDepth) => new SdtFormatOptions { MaxDepth = value },
        nameof(SdtFormatOptions.MaxNodes) => new SdtFormatOptions { MaxNodes = value },
        nameof(SdtFormatOptions.MaxTextCharacters) => new SdtFormatOptions { MaxTextCharacters = value },
        nameof(SdtFormatOptions.MaxWorkUnits) => new SdtFormatOptions { MaxWorkUnits = value },
        _ => new SdtFormatOptions { MaxOutputBytes = value },
    });

    private static long Allocated(WebTemplate template) => Allocated(template, ExampleHarness.Options(), code: null);

    /// <summary>The bytes one refused generation allocates on this thread; the refusal is <paramref name="code"/> when given.</summary>
    private static long Allocated(WebTemplate template, SdtFormatOptions options, string? code)
    {
        TemplateExampleGenerator.Generate(template, options, CancellationToken.None);
        long before = GC.GetAllocatedBytesForCurrentThread();
        SdtReadResult result = TemplateExampleGenerator.Generate(template, options, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        result.IsSuccess.ShouldBeFalse();
        if (code is not null)
        {
            result.Issues[0].Code.ShouldBe(code);
        }

        return allocated;
    }

    /// <summary>An entry whose required tree holds <paramref name="width"/> optional text elements: its occurrence plans that many children.</summary>
    private static WebTemplate Wide(int width)
    {
        var items = new System.Text.StringBuilder();
        var terms = new System.Text.StringBuilder(Term("at0000", "Entry"));
        for (int index = 1; index <= width; index++)
        {
            string code = "at" + (1000 + index).ToString(System.Globalization.CultureInfo.InvariantCulture);
            items.Append(Item(code, Complex("DV_TEXT", string.Empty, lower: 1), lower: 0));
            terms.Append(Term(code, "T" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return ExampleOpt.Template(Entry(items.ToString(), terms.ToString()), new WebTemplateOptions { MaxNodes = 1_000_000 });
    }

    /// <summary>
    /// An entry whose required tree needs one item, which only an optional element named one of <paramref name="width"/>
    /// listed names can be; its text value admits no text, so every name fails as the filler.
    /// </summary>
    private static WebTemplate FailingNames(int width)
    {
        string[] names = [.. Enumerable.Range(1, width).Select(index => "N" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        string element = Complex("ELEMENT", "at0001", NameList(open: false, names) + Single("value", PatternText("[0-9]+")), lower: 0, upper: 1);
        return ExampleOpt.Template(Entry(element, Term("at0000", "Entry") + Term("at0001", "Named"), lower: 1), new WebTemplateOptions { MaxNodes = 1_000_000 });
    }

    /// <summary>An entry whose element is a local coded text of <paramref name="codes"/> codes whose default is the last.</summary>
    private static WebTemplate DefaultLast(int codes)
    {
        var list = new System.Text.StringBuilder();
        var terms = new System.Text.StringBuilder(Term("at0000", "Entry") + Term("at0001", "Coded"));
        for (int index = 0; index < codes; index++)
        {
            string code = "at" + (1000 + index).ToString(System.Globalization.CultureInfo.InvariantCulture);
            list.Append("<code_list>").Append(code).Append("</code_list>");
            terms.Append(Term(code, "C" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        string last = "at" + (1000 + codes - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string phrase = $"""<children xsi:type="C_CODE_PHRASE"><rm_type_name>CODE_PHRASE</rm_type_name>{Occurrences(1, 1)}<node_id />"""
            + $"<assumed_value><terminology_id><value>local</value></terminology_id><code_string>{last}</code_string></assumed_value>"
            + $"<terminology_id><value>local</value></terminology_id>{list}</children>";
        string coded = Complex("DV_CODED_TEXT", string.Empty, Single("defining_code", phrase, 1, 1), lower: 1);
        return ExampleOpt.Template(Entry(Item("at0001", coded), terms.ToString()), new WebTemplateOptions { MaxNodes = 1_000_000 });
    }

    /// <summary>An entry whose date time's assumed value has fractional seconds that make it <paramref name="length"/> characters long.</summary>
    private static WebTemplate LongAssumedDateTime(int length)
    {
        const string Head = "2001-02-03T04:05:06.";
        string assumed = Head + new string('0', length - Head.Length - 1) + "Z";
        string value = ExampleOpt.Value("DV_DATE_TIME", "value", "DATE_TIME", $"""<item xsi:type="C_DATE_TIME"><assumed_value>{assumed}</assumed_value></item>""");
        return ExampleOpt.Template(Entry(Item("at0001", value), Term("at0000", "Entry") + Term("at0001", "Temporal")), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>An entry whose element repeats <paramref name="repeats"/> times, its value either of the unknown type <paramref name="rmType"/> or a text, in that order.</summary>
    private static WebTemplate UnknownThenText(string rmType, int repeats)
    {
        string values = Complex(rmType, string.Empty, lower: 0) + Complex("DV_TEXT", string.Empty, lower: 0);
        string element = Complex("ELEMENT", "at0001", Single("value", values, 1, 1), lower: repeats, upper: null);
        return ExampleOpt.Template(Entry(element, Term("at0000", "Entry") + Term("at0001", "Either")), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>
    /// The operator rows, the category <c>433</c> in <paramref name="language"/>, and <paramref name="count"/> category rows
    /// in other languages: when <paramref name="near"/>, of its length and differing only in their last eight characters;
    /// otherwise those languages with one more character.
    /// </summary>
    private static ImmutableArray<SdtTerminologyRow> OtherLanguageRows(string language, int count, bool near) =>
    [
        .. ExampleHarness.Rows,
        new("composition category", language, "433", "event"),
        .. Enumerable.Range(0, count).Select(index => new SdtTerminologyRow(
            "composition category", language[..^8] + index.ToString("D8", System.Globalization.CultureInfo.InvariantCulture) + (near ? string.Empty : "x"), "433", "event")),
    ];

    /// <summary>The operator rows and <paramref name="count"/> English category rows whose codes, of <paramref name="length"/> characters, differ only in their last eight and sort after every other.</summary>
    private static ImmutableArray<SdtTerminologyRow> LongCodeRows(int count, int length)
    {
        string stem = "9" + new string('0', length - 9);
        return [.. ExampleHarness.Rows, .. Enumerable.Range(0, count).Select(index => new SdtTerminologyRow("composition category", "en", stem + index.ToString("D8", System.Globalization.CultureInfo.InvariantCulture), "long"))];
    }

    /// <summary>
    /// An entry whose ordinal's first row has a short local code and is written; <paramref name="count"/> further rows
    /// have codes of <paramref name="length"/> characters that differ only in their last eight.
    /// </summary>
    private static WebTemplate LongOrdinalRows(int count, int length)
    {
        string stem = "at" + new string('0', length - 10);
        string[] codes = [.. Enumerable.Range(0, count).Select(index => stem + index.ToString("D8", System.Globalization.CultureInfo.InvariantCulture))];
        (int, string)[] rows = [(1, "at0010"), .. codes.Select((code, index) => (index + 2, code))];
        string terms = Term("at0000", "Entry") + Term("at0001", "Ordinal") + Term("at0010", "One") + string.Concat(codes.Select((code, index) => Term(code, "R" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        return ExampleOpt.Template(Entry(Item("at0001", Ordinal(rows)), terms), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>An entry whose ordinal's one row has a local code of <paramref name="length"/> characters.</summary>
    private static WebTemplate LongOrdinalCode(int length)
    {
        string code = "at" + new string('0', length - 2);
        return ExampleOpt.Template(Entry(Item("at0001", Ordinal([(1, code)])), Term("at0000", "Entry") + Term("at0001", "Ordinal") + Term(code, "One")), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>A required section that holds nothing, named by the one local code of <paramref name="length"/> characters.</summary>
    private static WebTemplate LongCodedName(int length)
    {
        string code = "at" + new string('0', length - 2);
        string name = Single("name", Complex("DV_CODED_TEXT", string.Empty, Single("defining_code", CodePhrase("local", code), 1, 1), lower: 1), 1, 1);
        string section = Required(Root("SECTION", "openEHR-EHR-SECTION.sdt_named.v1", name, Term("at0000", "Section") + Term(code, "Coded")));
        return WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(section)), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>
    /// An entry whose tree requires <paramref name="repeats"/> clusters, each holding a required text element; the
    /// cluster's RM type is <c>CLUSTER</c> with <paramref name="padding"/> spaces inside the name, which the registry ignores.
    /// </summary>
    private static WebTemplate PaddedClusters(int padding, int repeats)
    {
        string cluster = Complex("CLU" + new string(' ', padding) + "STER", "at0001", Multiple("items", Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1)), 1, null), lower: repeats, upper: null);
        return ExampleOpt.Template(Entry(cluster, Term("at0000", "Entry") + Term("at0001", "Cluster") + Term("at0002", "Text")), new WebTemplateOptions { MaxTextCharacters = 100_000_000 });
    }

    /// <summary>A template in <paramref name="language"/> whose entry requires <paramref name="repeats"/> repeats of a local coded text with one labelled code.</summary>
    private static WebTemplate LabelledRepeats(string language, int repeats)
    {
        string item = Item("at0001", CodedTextWithDefault("at0010", "at0010"), lower: repeats, upper: null);
        string opt = Composition(Entry(item, Term("at0000", "Entry") + Term("at0001", "Coded") + Term("at0010", "Ten")))
            .Replace("<code_string>en</code_string></language>", $"<code_string>{language}</code_string></language>", StringComparison.Ordinal);
        return WebTemplateGenerator.Generate(OptFixtures.Parse(opt), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>An entry whose duration's range has the inclusive lower bound zero written with <paramref name="length"/> characters.</summary>
    private static WebTemplate ZeroDurationLower(int length)
    {
        string range = Range("range", "P" + new string('0', length - 2) + "D", true, null, false);
        string value = ExampleOpt.Value("DV_DURATION", "value", "DURATION", $"""<item xsi:type="C_DURATION">{range}</item>""");
        return ExampleOpt.Template(Entry(Item("at0001", value), Term("at0000", "Entry") + Term("at0001", "Duration")));
    }

    /// <summary>An entry whose temporal element of <paramref name="rmType"/> has a range whose inclusive lower bound is <paramref name="prefix"/> padded with fractional zeros to <paramref name="length"/> characters.</summary>
    private static WebTemplate LongBound(string rmType, string prefix, int length)
    {
        string range = Range("range", prefix + new string('0', length - prefix.Length), true, null, false);
        string value = rmType == "DV_TIME" ? Time(null, range) : ExampleOpt.DateTime(null, range);
        return ExampleOpt.Template(Entry(Item("at0001", value), Term("at0000", "Entry") + Term("at0001", "Temporal")));
    }

    /// <summary>An entry whose temporal element of <paramref name="rmType"/> has a pattern of its grammar's first component padded to <paramref name="length"/> characters.</summary>
    private static WebTemplate LongPattern(string rmType, int length)
    {
        (string first, string primitive, string item) = rmType switch
        {
            "DV_DATE" => ("YYYY-", "DATE", "C_DATE"),
            "DV_TIME" => ("HH:", "TIME", "C_TIME"),
            _ => ("YYYY-MM-DDTHH:", "DATE_TIME", "C_DATE_TIME"),
        };
        string pattern = first + new string('x', length - first.Length);
        string value = ExampleOpt.Value(rmType, "value", primitive, $"""<item xsi:type="{item}"><pattern>{pattern}</pattern></item>""");
        return ExampleOpt.Template(Entry(Item("at0001", value), Term("at0000", "Entry") + Term("at0001", "Temporal")));
    }

    /// <summary>An entry whose quantity has <paramref name="count"/> unit rows of <paramref name="length"/>-character units that differ only in their last eight, and an assumed value in units of the same length that no row has.</summary>
    private static WebTemplate UnlistedQuantityUnits(int count, int length)
    {
        string stem = new('u', length - 8);
        string[] rows = [.. Enumerable.Range(0, count).Select(index => Row(stem + index.ToString("D8", System.Globalization.CultureInfo.InvariantCulture), Range("magnitude", "0.0", true, "10.0", true)))];
        string quantity = QuantityWithDefault($"<magnitude>1.0</magnitude><units>{stem}99999999</units>", rows);
        return ExampleOpt.Template(Entry(Item("at0001", quantity), Term("at0000", "Entry") + Term("at0001", "Quantity")), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>An entry whose local coded text lists <paramref name="count"/> labelled codes of <paramref name="length"/> characters that differ only in their last eight; its default is the last.</summary>
    private static WebTemplate LongCodesDefaultLast(int count, int length)
    {
        string stem = "at" + new string('0', length - 10);
        string[] codes = [.. Enumerable.Range(0, count).Select(index => stem + index.ToString("D8", System.Globalization.CultureInfo.InvariantCulture))];
        string terms = Term("at0000", "Entry") + Term("at0001", "Coded") + string.Concat(codes.Select((code, index) => Term(code, "C" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        return ExampleOpt.Template(Entry(Item("at0001", CodedTextWithDefault(codes[^1], codes)), terms), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>
    /// An entry whose text element lists <paramref name="count"/> texts of <paramref name="length"/> characters that differ
    /// only in their last eight, and whose default, of the same length, is none of them.
    /// </summary>
    private static WebTemplate UnlistedTextDefault(int count, int length)
    {
        string stem = new('a', length - 8);
        string list = string.Concat(Enumerable.Range(0, count).Select(index => "<list>" + stem + index.ToString("D8", System.Globalization.CultureInfo.InvariantCulture) + "</list>"));
        string value = ExampleOpt.Value("DV_TEXT", "value", "STRING", $"""<item xsi:type="C_STRING">{list}<assumed_value>{stem}99999999</assumed_value></item>""");
        return ExampleOpt.Template(Entry(Item("at0001", value), Term("at0000", "Entry") + Term("at0001", "Listed")), new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
    }

    /// <summary>An entry whose date time element repeats <paramref name="repeats"/> times, its value constraint listing <paramref name="attributes"/> other attributes before <c>value</c>.</summary>
    private static WebTemplate AttributesBeforeValue(int attributes, int repeats)
    {
        string extra = string.Concat(Enumerable.Range(0, attributes).Select(index => Single("extra" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Empty)));
        string value = Complex("DV_DATE_TIME", string.Empty, extra + Single("value", Primitive("DATE_TIME", """<item xsi:type="C_DATE_TIME" />"""), 1, 1), lower: 1);
        return ExampleOpt.Template(Entry(Item("at0001", value, lower: repeats, upper: null), Term("at0000", "Entry") + Term("at0001", "Temporal")));
    }

    /// <summary>An entry whose text element's default is <paramref name="length"/> characters long.</summary>
    private static WebTemplate LongText(int length) => LongText(new string('a', length), new string('a', length));

    /// <summary>An entry whose text element's default is the XML text <paramref name="xml"/>, read as <paramref name="expected"/>.</summary>
    private static WebTemplate LongText(string xml, string expected)
    {
        WebTemplate template = ExampleOpt.Template(
            Entry(Item("at0001", ExampleOpt.Value("DV_TEXT", "value", "STRING", $"""<item xsi:type="C_STRING"><assumed_value>{xml}</assumed_value></item>""")), Term("at0000", "Entry") + Term("at0001", "Long")),
            new WebTemplateOptions { MaxTextCharacters = 10_000_000 });
        Rm.Composition example = ExampleHarness.Generate(template).Example();
        ((DvText)((Element)((ItemTree)((AdminEntry)example.Content![0]).Data!).Items![0]).Value!).Value.ShouldBe(expected);
        return template;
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
