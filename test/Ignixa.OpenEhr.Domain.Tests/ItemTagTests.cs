// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class ItemTagTests
{
    [Fact]
    public void GivenValidValues_WhenConstructed_ThenThePropertiesAreThem()
    {
        var tag = new ItemTag("risk", "high", "/content[at0001]");

        tag.Key.ShouldBe("risk");
        tag.Value.ShouldBe("high");
        tag.TargetPath.ShouldBe("/content[at0001]");
    }

    [Fact]
    public void GivenNoValueAndNoTargetPath_WhenConstructed_ThenBothAreNull()
    {
        var tag = new ItemTag("risk", null, null);

        tag.Value.ShouldBeNull();
        tag.TargetPath.ShouldBeNull();
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("naïve ключ 標籤")]
    [InlineData("a;b,c\"d=e")]
    [InlineData("\U0001F600 pair")]
    public void GivenTextWithInteriorSpacesPunctuationOrNonAsciiCharacters_WhenConstructed_ThenItIsKeptCharacterForCharacter(string text)
    {
        var tag = new ItemTag(text, text, text);

        tag.Key.ShouldBe(text);
        tag.Value.ShouldBe(text);
        tag.TargetPath.ShouldBe(text);
    }

    [Fact]
    public void GivenAValueWithLeadingAndTrailingSpaces_WhenConstructed_ThenItIsKept()
    {
        new ItemTag("k", " v ", null).Value.ShouldBe(" v ");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" k")]
    [InlineData("k ")]
    [InlineData("\u00A0k")]
    [InlineData("k\u2003")]
    [InlineData("a\tb")]
    [InlineData("a\u0000b")]
    [InlineData("a\u007Fb")]
    public void GivenAnInvalidKey_WhenConstructed_ThenItThrowsArgumentException(string key)
    {
        Should.Throw<ArgumentException>(() => new ItemTag(key, null, null)).ParamName.ShouldBe("key");
    }

    [Fact]
    public void GivenANullKey_WhenConstructed_ThenItThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => new ItemTag(null!, null, null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\nb")]
    [InlineData("a\u0085b")]
    public void GivenAnInvalidValue_WhenConstructed_ThenItThrowsArgumentException(string value)
    {
        Should.Throw<ArgumentException>(() => new ItemTag("k", value, null)).ParamName.ShouldBe("value");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/a\rb")]
    public void GivenAnInvalidTargetPath_WhenConstructed_ThenItThrowsArgumentException(string targetPath)
    {
        Should.Throw<ArgumentException>(() => new ItemTag("k", null, targetPath)).ParamName.ShouldBe("targetPath");
    }

    [Fact]
    public void GivenTheBounds_WhenConstructed_ThenTheLongestTextsAreAcceptedAndOneMoreCharacterIsNot()
    {
        ItemTag.MaxKeyLength.ShouldBe(256);
        ItemTag.MaxValueLength.ShouldBe(4096);
        ItemTag.MaxTargetPathLength.ShouldBe(2048);

        _ = new ItemTag(new string('k', 256), new string('v', 4096), new string('p', 2048));

        Should.Throw<ArgumentException>(() => new ItemTag(new string('k', 257), null, null)).ParamName.ShouldBe("key");
        Should.Throw<ArgumentException>(() => new ItemTag("k", new string('v', 4097), null)).ParamName.ShouldBe("value");
        Should.Throw<ArgumentException>(() => new ItemTag("k", null, new string('p', 2049))).ParamName.ShouldBe("targetPath");
    }

    [Fact]
    public void GivenTwoTagsWithTheSameValues_WhenCompared_ThenTheyAreEqual()
    {
        new ItemTag("k", "v", "/p").ShouldBe(new ItemTag("k", "v", "/p"));
        new ItemTag("k", "v", "/p").ShouldNotBe(new ItemTag("K", "v", "/p"));
    }
}
