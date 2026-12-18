// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Queries;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class QueryVersionPatternTests
{
    [Theory]
    [InlineData("", false, "")]
    [InlineData("1", false, "1")]
    [InlineData("10", false, "10")]
    [InlineData("1.2", false, "1.2")]
    [InlineData("0.0", false, "0.0")]
    [InlineData("1.2.3", true, "1.2.3")]
    [InlineData("0.0.0", true, "0.0.0")]
    public void GivenAValidPattern_WhenParsed_ThenItRoundTrips(string text, bool isExact, string expected)
    {
        QueryVersionPattern.TryParse(text, out QueryVersionPattern parsed).ShouldBeTrue();

        parsed.IsExact.ShouldBe(isExact);
        parsed.ToString().ShouldBe(expected);
        QueryVersionPattern.Parse(text).ShouldBe(parsed);
    }

    [Fact]
    public void GivenNoText_WhenParsed_ThenItIsThePatternThatSelectsEveryVersion()
    {
        QueryVersionPattern.TryParse(null, out QueryVersionPattern parsed).ShouldBeTrue();

        parsed.ShouldBe(QueryVersionPattern.Any);
        parsed.ShouldBe(default);
        parsed.IsExact.ShouldBeFalse();
        parsed.Matches(new QueryVersion(0, 0, 0)).ShouldBeTrue();
        parsed.Matches(new QueryVersion(99, 99, 99)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("01")]
    [InlineData("1.02")]
    [InlineData("1.2.03")]
    [InlineData("1.2.3.4")]
    [InlineData("1.")]
    [InlineData(".1")]
    [InlineData("1..3")]
    [InlineData("1.2.3-beta")]
    [InlineData("1.2.3+build")]
    [InlineData("x")]
    [InlineData("-1")]
    [InlineData("1 ")]
    [InlineData("2147483648")]
    [InlineData("1.2147483648")]
    [InlineData("1.2.2147483648")]
    public void GivenAnInvalidPattern_WhenParsed_ThenItIsRefused(string text)
    {
        QueryVersionPattern.TryParse(text, out QueryVersionPattern parsed).ShouldBeFalse();

        parsed.ShouldBe(default);
        Should.Throw<FormatException>(() => QueryVersionPattern.Parse(text));
    }

    [Theory]
    [InlineData("", "1.2.3", true)]
    [InlineData("1", "1.2.3", true)]
    [InlineData("1", "10.0.0", false)]
    [InlineData("1", "2.0.0", false)]
    [InlineData("1.2", "1.2.3", true)]
    [InlineData("1.2", "1.20.0", false)]
    [InlineData("1.2", "1.3.0", false)]
    [InlineData("1.2.3", "1.2.3", true)]
    [InlineData("1.2.3", "1.2.30", false)]
    [InlineData("1.2.3", "1.2.4", false)]
    public void GivenAPattern_WhenMatchingAVersion_ThenItMatchesOnWholeNumbersOfItsPrefix(string pattern, string version, bool expected)
    {
        QueryVersionPattern.Parse(pattern).Matches(QueryVersion.Parse(version)).ShouldBe(expected);
    }

    [Fact]
    public void GivenAnExactPattern_WhenReadingItsVersion_ThenItIsTheVersion()
    {
        QueryVersionPattern.Parse("1.2.3").ExactVersion.ShouldBe(new QueryVersion(1, 2, 3));
        QueryVersionPattern.Exact(new QueryVersion(4, 5, 6)).ToString().ShouldBe("4.5.6");
        QueryVersionPattern.Exact(new QueryVersion(4, 5, 6)).IsExact.ShouldBeTrue();
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("1")]
    [InlineData("")]
    public void GivenAPartialPattern_WhenReadingItsExactVersion_ThenThereIsNone(string pattern)
    {
        QueryVersionPattern.Parse(pattern).ExactVersion.ShouldBeNull();
    }

    [Theory]
    [InlineData("", "1.0.0")]
    [InlineData("2", "2.0.0")]
    [InlineData("2.1", "2.1.0")]
    [InlineData("2.1.7", "2.1.7")]
    [InlineData("0", "0.0.0")]
    public void GivenAPattern_WhenCompletedWithZeros_ThenItIsTheFirstVersionItCanSelect(string pattern, string expected)
    {
        QueryVersionPattern.Parse(pattern).FirstVersion().ShouldBe(QueryVersion.Parse(expected));
    }
}
