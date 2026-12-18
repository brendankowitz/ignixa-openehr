// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Sdt.Tests.Parsing;

public class SdtFormatOptionsTests
{
    [Fact]
    public void GivenNoSettings_WhenOptionsCreated_ThenDefaultsAreTheDocumentedLimits()
    {
        var options = new SdtFormatOptions();

        options.MaxInputBytes.ShouldBe(67_108_864);
        options.MaxKeys.ShouldBe(100_000);
        options.MaxKeyLength.ShouldBe(4096);
        options.MaxSegments.ShouldBe(128);
        options.MaxSuffixes.ShouldBe(2);
        options.MaxIndex.ShouldBe(99_999);
        options.MaxArrayLength.ShouldBe(100_000);
        options.MaxDepth.ShouldBe(128);
        options.MaxValueBytes.ShouldBe(8_388_608);
        options.MaxNodes.ShouldBe(200_000);
        options.MaxTextCharacters.ShouldBe(33_554_432L);
        options.MaxWorkUnits.ShouldBe(4_000_000);
        options.MaxIssues.ShouldBe(1024);
        options.MaxOutputBytes.ShouldBe(67_108_864);
        options.Clock.ShouldBeSameAs(TimeProvider.System);
        options.TerminologyRows.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void GivenNonPositiveLimit_WhenSet_ThenItIsRejected(int value)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxInputBytes = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxKeys = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxKeyLength = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxSegments = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxSuffixes = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxArrayLength = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxDepth = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxValueBytes = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxNodes = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxTextCharacters = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxWorkUnits = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxIssues = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxOutputBytes = value });
    }

    [Fact]
    public void GivenMaxIndex_WhenSetToZeroOrNegative_ThenZeroIsKeptAndNegativeRejected()
    {
        new SdtFormatOptions { MaxIndex = 0 }.MaxIndex.ShouldBe(0);
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxIndex = -1 });
    }

    [Fact]
    public void GivenValuesAtTheHardCeilings_WhenSet_ThenTheyAreKeptAndOneMoreIsRejected()
    {
        int belowArrayMax = Array.MaxLength - 1;
        var options = new SdtFormatOptions
        {
            MaxSegments = 256,
            MaxSuffixes = 2,
            MaxDepth = 256,
            MaxIndex = int.MaxValue - 1,
            MaxInputBytes = belowArrayMax,
            MaxValueBytes = belowArrayMax,
            MaxOutputBytes = belowArrayMax,
            MaxArrayLength = belowArrayMax,
            MaxKeyLength = Array.MaxLength / 6,
        };

        (options.MaxSegments, options.MaxSuffixes, options.MaxDepth, options.MaxIndex).ShouldBe((256, 2, 256, int.MaxValue - 1));
        (options.MaxInputBytes, options.MaxValueBytes, options.MaxOutputBytes, options.MaxArrayLength).ShouldBe((belowArrayMax, belowArrayMax, belowArrayMax, belowArrayMax));
        options.MaxKeyLength.ShouldBe(Array.MaxLength / 6);
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxSegments = 257 });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxSuffixes = 3 });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxDepth = 257 });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxIndex = int.MaxValue });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxInputBytes = Array.MaxLength });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxValueBytes = Array.MaxLength });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxOutputBytes = Array.MaxLength });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxArrayLength = Array.MaxLength });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxKeyLength = (Array.MaxLength / 6) + 1 });
    }

    [Fact]
    public void GivenOptions_WhenCopiedWithAnInvalidValue_ThenTheCopyIsRejected() =>
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions() with { MaxSegments = 0 });

    [Fact]
    public void GivenClock_WhenSet_ThenNullIsRejectedAndAnotherIsKept()
    {
        var clock = new FixedClock();

        new SdtFormatOptions { Clock = clock }.Clock.ShouldBeSameAs(clock);
        Should.Throw<ArgumentNullException>(() => new SdtFormatOptions { Clock = null! });
    }

    [Fact]
    public void GivenTerminologyRows_WhenSet_ThenTheyAreKeptAndInvalidListsRejected()
    {
        var row = new SdtTerminologyRow("participation mode", "en", "193", "not specified");

        new SdtFormatOptions { TerminologyRows = [row] }.TerminologyRows.ShouldBe([row]);
        Should.Throw<ArgumentException>(() => new SdtFormatOptions { TerminologyRows = default });
        Should.Throw<ArgumentException>(() => new SdtFormatOptions { TerminologyRows = [row, null!] });
    }

    [Fact]
    public void GivenEmptyTermPart_WhenRowCreated_ThenArgumentException()
    {
        Should.Throw<ArgumentException>(() => new SdtTerminologyRow(string.Empty, "en", "193", "x")).ParamName.ShouldBe("Group");
        Should.Throw<ArgumentException>(() => new SdtTerminologyRow("g", string.Empty, "193", "x")).ParamName.ShouldBe("Language");
        Should.Throw<ArgumentException>(() => new SdtTerminologyRow("g", "en", string.Empty, "x")).ParamName.ShouldBe("Code");
        Should.Throw<ArgumentException>(() => new SdtTerminologyRow("g", "en", "193", string.Empty)).ParamName.ShouldBe("Display");
    }

    [Fact]
    public void GivenLongPath_WhenIssueCreated_ThenPathIsClippedTo512WithEllipsis()
    {
        var issue = new SdtIssue("/" + new string('a', 1000), "invalid-segment", "Expected a field segment.", SdtIssueSeverity.Error);

        issue.Path.Length.ShouldBe(512);
        issue.Path.ShouldEndWith("aaa...");
        (issue.Kind, issue.Span, issue.FieldOrdinal).ShouldBe((null, null, null));
    }

    [Fact]
    public void GivenInvalidIssueParts_WhenIssueCreated_ThenTheyAreRejected()
    {
        Should.Throw<ArgumentNullException>(() => new SdtIssue(null!, "c", "m", SdtIssueSeverity.Error));
        Should.Throw<ArgumentNullException>(() => new SdtIssue("/", null!, "m", SdtIssueSeverity.Error));
        Should.Throw<ArgumentNullException>(() => new SdtIssue("/", "c", null!, SdtIssueSeverity.Error));
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtIssue("/", "c", "m", (SdtIssueSeverity)7));
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtIssue("/", "c", "m", SdtIssueSeverity.Error, (SdtIssueKind)70));
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtIssue("/", "c", "m", SdtIssueSeverity.Error, FieldOrdinal: -1));
        new SdtIssue("/", "c", "m", SdtIssueSeverity.Warning, FieldOrdinal: 0).FieldOrdinal.ShouldBe(0);
    }

    [Fact]
    public void GivenNegativeOrOverflowingSpan_WhenCreated_ThenArgumentOutOfRange()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtSpan(-1, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtSpan(0, -1));
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtSpan(int.MaxValue, 1));
        new SdtSpan(int.MaxValue, 0).End.ShouldBe(int.MaxValue);
    }

    private sealed class FixedClock : TimeProvider;
}
