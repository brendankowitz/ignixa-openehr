// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class TemplateRevisionTests
{
    [Theory]
    [InlineData("abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData("", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("caf\u00e9", "850f7dc43910ff890f8879c0ed26fe697c93a067ad93a7d50f466a7028a9bf4e")]
    [InlineData("a\r\nb", "18745f36a05e29072709042d6062ce54f1b08ff36c27ba80c39f81fb010c8ce2")]
    [InlineData("\U0001F600", "f0443a342c5ef54783a111b51ba56c938e474c32324d90c3a60c9c8e3a37e2d9")]
    public void GivenText_WhenItsRevisionIsTaken_ThenItIsTheLowerCaseHexSha256OfItsUtf8Bytes(string optXml, string expected)
    {
        TemplateRevision.Of(optXml).Value.ShouldBe(expected);
    }

    [Fact]
    public void GivenTextWithALeadingByteOrderMark_WhenItsRevisionIsTaken_ThenTheMarkIsHashedAsPartOfTheText()
    {
        TemplateRevision withMark = TemplateRevision.Of("\uFEFFabc");

        withMark.Value.ShouldBe("1c28dc3f1f804a1ad9c9b4b4cf5e2658d16ad4ed08e3020d04a8d2865018947c");
        withMark.ShouldNotBe(TemplateRevision.Of("abc"));
    }

    [Fact]
    public void GivenTextWithAnUnpairedSurrogate_WhenItsRevisionIsTaken_ThenItThrows()
    {
        // Built at run time: a lone surrogate in an attribute argument does not survive the metadata's UTF-8 encoding.
        string highAlone = new((char)0xD800, 1);
        string lowInside = string.Concat("a", new string((char)0xDC00, 1), "b");

        Should.Throw<EncoderFallbackException>(() => TemplateRevision.Of(highAlone));
        Should.Throw<EncoderFallbackException>(() => TemplateRevision.Of(lowInside));
    }

    [Fact]
    public void GivenNull_WhenItsRevisionIsTaken_ThenItThrows()
    {
        Should.Throw<ArgumentNullException>(() => TemplateRevision.Of(null!));
    }

    [Fact]
    public void GivenTheSameText_WhenItsRevisionIsTakenTwice_ThenTheRevisionsAreEqualAndPrintAsTheirValue()
    {
        TemplateRevision first = TemplateRevision.Of("<template/>");
        TemplateRevision second = TemplateRevision.Of(new string("<template/>".AsSpan()));

        first.ShouldBe(second);
        first.GetHashCode().ShouldBe(second.GetHashCode());
        first.ToString().ShouldBe(first.Value);
        first.ShouldNotBe(TemplateRevision.Of("<template />"));
    }
}
