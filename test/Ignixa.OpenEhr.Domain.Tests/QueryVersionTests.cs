// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Queries;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class QueryVersionTests
{
    private static readonly string[] Shuffled = ["10.0.0", "2.0.0", "1.10.0", "1.2.0", "1.0.10", "1.0.9", "1.0.0", "0.0.0"];

    [Theory]
    [InlineData("0.0.0", 0, 0, 0)]
    [InlineData("1.0.0", 1, 0, 0)]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("10.20.30", 10, 20, 30)]
    [InlineData("2147483647.2147483647.2147483647", int.MaxValue, int.MaxValue, int.MaxValue)]
    public void GivenAValidVersion_WhenParsed_ThenItsPartsAreNumeric(string text, int major, int minor, int patch)
    {
        QueryVersion.TryParse(text, out QueryVersion parsed).ShouldBeTrue();

        parsed.ShouldBe(new QueryVersion(major, minor, patch));
        parsed.ToString().ShouldBe(text);
        QueryVersion.Parse(text).ShouldBe(parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("00.0.0")]
    [InlineData("1.2.3-beta")]
    [InlineData("1.2.3+build")]
    [InlineData("1.2.")]
    [InlineData(".1.2")]
    [InlineData("1..2")]
    [InlineData("-1.0.0")]
    [InlineData("+1.0.0")]
    [InlineData("1.0.0 ")]
    [InlineData(" 1.0.0")]
    [InlineData("a.b.c")]
    [InlineData("1.0.\u0661")]
    [InlineData("2147483648.0.0")]
    [InlineData("0.2147483648.0")]
    [InlineData("0.0.2147483648")]
    [InlineData("99999999999999999999.0.0")]
    public void GivenAnInvalidVersion_WhenParsed_ThenItIsRefused(string? text)
    {
        QueryVersion.TryParse(text, out QueryVersion parsed).ShouldBeFalse();

        parsed.ShouldBe(default);
        Should.Throw<FormatException>(() => QueryVersion.Parse(text));
    }

    [Fact]
    public void GivenANegativePart_WhenConstructed_ThenItThrows()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new QueryVersion(-1, 0, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => new QueryVersion(0, -1, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => new QueryVersion(0, 0, -1));
    }

    [Fact]
    public void GivenVersionsAcrossTheLexicalBoundaries_WhenSorted_ThenTheOrderIsNumeric()
    {
        QueryVersion[] sorted = [.. Shuffled.Select(QueryVersion.Parse).Order()];

        sorted.Select(v => v.ToString()).ShouldBe(["0.0.0", "1.0.0", "1.0.9", "1.0.10", "1.2.0", "1.10.0", "2.0.0", "10.0.0"]);
    }

    [Fact]
    public void GivenTwoVersions_WhenComparedByOperators_ThenTheyAgreeWithCompareTo()
    {
        var low = new QueryVersion(1, 0, 9);
        var high = new QueryVersion(1, 0, 10);

        (low < high).ShouldBeTrue();
        (low <= high).ShouldBeTrue();
        (high > low).ShouldBeTrue();
        (high >= low).ShouldBeTrue();
        (low > high).ShouldBeFalse();
        (low >= high).ShouldBeFalse();
        (high < low).ShouldBeFalse();
        (high <= low).ShouldBeFalse();
        var sameAsLow = new QueryVersion(1, 0, 9);
        low.CompareTo(sameAsLow).ShouldBe(0);
        (low <= sameAsLow).ShouldBeTrue();
        (low >= sameAsLow).ShouldBeTrue();
        (low < sameAsLow).ShouldBeFalse();
        (low > sameAsLow).ShouldBeFalse();
    }

    [Fact]
    public void GivenAVersion_WhenAskedForTheNextPatch_ThenThePatchIsIncremented()
    {
        new QueryVersion(1, 0, 9).NextPatch().ShouldBe(new QueryVersion(1, 0, 10));
        new QueryVersion(2, 3, 0).NextPatch().ShouldBe(new QueryVersion(2, 3, 1));
        new QueryVersion(0, 0, int.MaxValue - 1).NextPatch().ShouldBe(new QueryVersion(0, 0, int.MaxValue));
    }

    [Fact]
    public void GivenAPatchAtTheMaximum_WhenAskedForTheNextPatch_ThenThereIsNone()
    {
        new QueryVersion(1, 2, int.MaxValue).NextPatch().ShouldBeNull();
    }
}
