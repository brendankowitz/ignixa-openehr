// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// <see cref="UuidText"/> accepts a UUID only as 36 characters in the 8-4-4-4-12 layout whose other characters are ASCII
/// hex digits. <see cref="Guid.TryParseExact(string?, string?, out Guid)"/> alone also takes a <c>0x</c> prefix or a
/// <c>+</c> sign inside a group, which would alias the plain spelling of the same UUID.
/// </summary>
public sealed class UuidTextTests
{
    public static TheoryData<string> LenientSpellings() =>
        new(
            "0xabcdef-0034-4234-9234-123456789012",
            "0Xabcdef-0034-4234-9234-123456789012",
            "+0abcdef-0034-4234-9234-123456789012",
            "00abcdef-0x34-4234-9234-123456789012");

    [Theory]
    [MemberData(nameof(LenientSpellings))]
    public void GivenAHexPrefixOrSignInsideAGroup_WhenParsing_ThenFalse(string text)
    {
        UuidText.TryParse(text, out Guid uuid).ShouldBeFalse();

        uuid.ShouldBe(Guid.Empty);
        UuidText.IsDLayout(text).ShouldBeFalse();
    }

    [Theory]
    [InlineData("00abcdef-0034-4234-9234-123456789012")]
    [InlineData("00ABCDEF-0034-4234-9234-123456789012")]
    public void GivenAHyphenatedUuidInEitherCase_WhenParsing_ThenTrue(string text)
    {
        UuidText.TryParse(text, out Guid uuid).ShouldBeTrue();

        uuid.ShouldBe(Guid.Parse("00abcdef-0034-4234-9234-123456789012"));
        UuidText.IsDLayout(text).ShouldBeTrue();
    }

    [Theory]
    [InlineData("00abcdef003442349234123456789012")]
    [InlineData("{00abcdef-0034-4234-9234-123456789012}")]
    [InlineData(" 00abcdef-0034-4234-9234-12345678901")]
    [InlineData("00abcdef_0034-4234-9234-123456789012")]
    [InlineData("00abcdef-0034-4234-9234-12345678901g")]
    [InlineData("")]
    public void GivenAnotherSpelling_WhenParsing_ThenFalse(string text)
    {
        UuidText.TryParse(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenNull_WhenParsing_ThenFalse()
    {
        UuidText.TryParse(null, out Guid uuid).ShouldBeFalse();

        uuid.ShouldBe(Guid.Empty);
    }

    [Theory]
    [InlineData("00abcdef003442349234123456789012", true)]
    [InlineData("00ABCDEF003442349234123456789012", true)]
    [InlineData("0xabcdef003442349234123456789012", false)]
    [InlineData("0Xabcdef003442349234123456789012", false)]
    [InlineData("+0abcdef003442349234123456789012", false)]
    [InlineData("00abcdef00344234923412345678901", false)]
    [InlineData("00abcdef-0034-4234-9234-123456789012", false)]
    public void GivenText_WhenCheckingTheNLayout_ThenOnlyThirtyTwoAsciiHexDigitsQualify(string text, bool expected)
    {
        UuidText.IsNLayout(text).ShouldBe(expected);
    }
}
