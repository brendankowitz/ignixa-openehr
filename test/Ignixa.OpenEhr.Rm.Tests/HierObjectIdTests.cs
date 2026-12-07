// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class HierObjectIdTests
{
    private const string Uuid = "8849182c-82ad-4088-a07f-48ead4180515";

    [Fact]
    public void GivenRootOnly_WhenParsed_ThenExtensionIsNullAndRoundTrips()
    {
        HierObjectId id = HierObjectId.Parse(Uuid);

        id.Root.ShouldBe(Uuid);
        id.Extension.ShouldBeNull();
        id.Value.ShouldBe(Uuid);
        id.ToString().ShouldBe(Uuid);
    }

    [Fact]
    public void GivenRootAndExtension_WhenParsed_ThenBothAreExposedAndRoundTrips()
    {
        string text = Uuid + "::local.ext";

        HierObjectId id = HierObjectId.Parse(text);

        id.Root.ShouldBe(Uuid);
        id.Extension.ShouldBe("local.ext");
        id.Value.ShouldBe(text);
    }

    [Theory]
    [InlineData("1.2.840.113556", null, "1.2.840.113556")]
    [InlineData("ehr.example.org", "a b", "ehr.example.org::a b")]
    public void GivenRootAndOptionalExtension_WhenCreated_ThenValueIsFormatted(string root, string? extension, string expected)
    {
        HierObjectId.Create(root, extension).Value.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("::")]
    [InlineData("::ext")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::")]
    [InlineData("not a uid")]
    [InlineData("bad!uid::ext")]
    [InlineData("a..b")]
    [InlineData("a.")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515\n")]
    public void GivenMalformedId_WhenTryParsed_ThenRejected(string? text)
    {
        HierObjectId.TryParse(text, out HierObjectId? id).ShouldBeFalse();

        id.ShouldBeNull();
    }

    [Theory]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::a::b", "a::b")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::::", "::")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515:::x", ":x")]
    public void GivenExtensionContainingSeparator_WhenParsed_ThenExtensionIsEverythingAfterTheFirstSeparator(
        string text, string extension)
    {
        HierObjectId id = HierObjectId.Parse(text);

        id.Root.ShouldBe("8849182c-82ad-4088-a07f-48ead4180515");
        id.Extension.ShouldBe(extension);
        id.Value.ShouldBe(text);
    }

    [Fact]
    public void GivenExtensionContainingSeparator_WhenCreated_ThenComponentsSurviveReparse()
    {
        HierObjectId created = HierObjectId.Create(Uuid, "x::y");

        HierObjectId reparsed = HierObjectId.Parse(created.Value!);

        reparsed.Root.ShouldBe(Uuid);
        reparsed.Extension.ShouldBe("x::y");
    }

    [Theory]
    [InlineData("a::b")]
    [InlineData("a::")]
    [InlineData("")]
    [InlineData("bad id")]
    public void GivenInvalidRoot_WhenCreated_ThenFormatExceptionNamesRoot(string root)
    {
        FormatException exception = Should.Throw<FormatException>(() => HierObjectId.Create(root, "ext"));

        exception.Message.ShouldContain("root");
    }

    [Fact]
    public void GivenRootContainingSeparatorAndNoExtension_WhenCreated_ThenFormatException()
    {
        Should.Throw<FormatException>(() => HierObjectId.Create("a::b"));
    }

    [Fact]
    public void GivenEmptyExtension_WhenCreated_ThenFormatException()
    {
        Should.Throw<FormatException>(() => HierObjectId.Create(Uuid, string.Empty));
    }

    [Fact]
    public void GivenMalformedId_WhenParsed_ThenFormatExceptionNamesInputAndPart()
    {
        FormatException exception = Should.Throw<FormatException>(() => HierObjectId.Parse("bad id"));

        exception.Message.ShouldContain("bad id");
        exception.Message.ShouldContain("root");
    }

    [Fact]
    public void GivenValueNotSet_WhenPartsRead_ThenInvalidOperation()
    {
        var id = new HierObjectId();

        Should.Throw<InvalidOperationException>(() => id.Root);
    }
}
