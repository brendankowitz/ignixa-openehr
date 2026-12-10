// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Api.Content;

namespace Ignixa.OpenEhr.Api.Tests.Content;

public sealed class TemplateXmlEncodingTests
{
    private const string Body = "<template><concept>caf\u00e9</concept></template>";

    [Fact]
    public void GivenUtf8BytesWithoutAnyEncodingHint_WhenDecoded_ThenUtf8IsUsed()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(Body);

        Decode(bytes, contentType: "application/xml").ShouldBe(Body);
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    [InlineData("utf-32")]
    public void GivenAByteOrderMark_WhenDecoded_ThenItSelectsTheEncodingAndIsNotPartOfTheText(string encodingName)
    {
        Encoding encoding = Encoding.GetEncoding(encodingName);
        byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes(Body)];

        Decode(bytes, contentType: "application/xml; charset=iso-8859-1").ShouldBe(Body);
    }

    [Fact]
    public void GivenACharsetAndNoByteOrderMark_WhenDecoded_ThenTheCharsetWinsOverTheDeclaration()
    {
        string document = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + Body;
        byte[] bytes = Encoding.Latin1.GetBytes(document);

        Decode(bytes, contentType: "application/xml; charset=\"ISO-8859-1\"").ShouldBe(document);
    }

    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>")]
    [InlineData("<?xml version='1.0' encoding='iso-8859-1' standalone='yes'?>")]
    [InlineData("<?xml version=\"1.0\"\r\n   encoding = \"latin1\" ?>")]
    public void GivenOnlyTheDeclarationNamesTheEncoding_WhenDecoded_ThenTheDeclaredEncodingIsUsed(string declaration)
    {
        string document = declaration + Body;
        byte[] bytes = Encoding.Latin1.GetBytes(document);

        Decode(bytes, contentType: "application/xml").ShouldBe(document);
    }

    [Theory]
    [InlineData("application/xml; charset=x-unknown")]
    [InlineData("application/xml; charset=utf-7")]
    public void GivenAnUnsupportedCharset_WhenDecoded_ThenFailsAsUnsupported(string contentType)
    {
        TemplateXmlEncoding.TryDecode(Encoding.UTF8.GetBytes(Body), contentType, out _, out string? error).ShouldBeFalse();

        error.ShouldBe(TemplateXmlEncoding.UnsupportedEncodingMessage);
    }

    [Fact]
    public void GivenAnUnsupportedDeclaredEncoding_WhenDecoded_ThenFailsAsUnsupported()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"x-unknown\"?>" + Body);

        TemplateXmlEncoding.TryDecode(bytes, "application/xml", out _, out string? error).ShouldBeFalse();

        error.ShouldBe(TemplateXmlEncoding.UnsupportedEncodingMessage);
    }

    [Fact]
    public void GivenADeclaredEncodingThatCannotHaveWrittenTheAsciiDeclaration_WhenDecoded_ThenFailsAsUnsupported()
    {
        byte[] bytes = Encoding.ASCII.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-16\"?><template/>");

        TemplateXmlEncoding.TryDecode(bytes, "application/xml", out _, out string? error).ShouldBeFalse();

        error.ShouldBe(TemplateXmlEncoding.UnsupportedEncodingMessage);
    }

    [Theory]
    [InlineData("application/xml")]
    [InlineData("application/xml; charset=utf-8")]
    public void GivenBytesThatAreInvalidInTheirEncoding_WhenDecoded_ThenFailsAsUndecodable(string contentType)
    {
        byte[] bytes = [.. Encoding.ASCII.GetBytes("<template>"), 0xC3, 0x28, .. Encoding.ASCII.GetBytes("</template>")];

        TemplateXmlEncoding.TryDecode(bytes, contentType, out _, out string? error).ShouldBeFalse();

        error.ShouldBe(TemplateXmlEncoding.InvalidBytesMessage);
    }

    [Fact]
    public void GivenATextWithoutADeclaration_WhenEncoded_ThenUtf8WithoutAByteOrderMark()
    {
        EncodedTemplate encoded = TemplateXmlEncoding.Encode(Body);

        encoded.Charset.ShouldBe("utf-8");
        encoded.ContentType.ShouldBe("application/xml; charset=utf-8");
        encoded.Bytes.ToArray().ShouldBe(Encoding.UTF8.GetBytes(Body));
    }

    [Fact]
    public void GivenADeclarationWithoutAnEncoding_WhenEncoded_ThenUtf8AsXmlDefaultsTo()
    {
        string document = "<?xml version=\"1.0\"?>" + Body;

        EncodedTemplate encoded = TemplateXmlEncoding.Encode(document);

        encoded.Charset.ShouldBe("utf-8");
        encoded.Bytes.ToArray().ShouldBe(Encoding.UTF8.GetBytes(document));
    }

    [Fact]
    public void GivenAStoredByteOrderMark_WhenEncodedAsUtf8_ThenNoByteOrderMarkIsEmitted()
    {
        EncodedTemplate encoded = TemplateXmlEncoding.Encode("\uFEFF<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + Body);

        encoded.Bytes.ToArray().Take(3).ShouldNotBe(new byte[] { 0xEF, 0xBB, 0xBF });
        Decoded(encoded).ShouldBe("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + Body);
    }

    [Fact]
    public void GivenAUtf16Declaration_WhenEncoded_ThenUtf16WithItsByteOrderMarkAndAMatchingCharset()
    {
        string document = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>" + Body;

        EncodedTemplate encoded = TemplateXmlEncoding.Encode(document);

        encoded.Charset.ShouldBe("UTF-16");
        encoded.Bytes.ToArray().Take(2).ShouldBe(new byte[] { 0xFF, 0xFE });
        Decoded(encoded).ShouldBe(document);
    }

    // An alias is rewritten to the encoding's standard name in the declaration and the charset alike. UTF-16 and UTF-32
    // in either byte order get the byte-order-neutral name, and a byte order mark that states the order, as XML requires.
    [Theory]
    [InlineData("ucs-2", "utf-16", 1200)]
    [InlineData("unicode", "utf-16", 1200)]
    [InlineData("UTF-16LE", "utf-16", 1200)]
    [InlineData("UTF-16BE", "utf-16", 1201)]
    [InlineData("unicodeFFFE", "utf-16", 1201)]
    [InlineData("UTF-32LE", "utf-32", 12000)]
    [InlineData("UTF-32BE", "utf-32", 12001)]
    [InlineData("latin1", "iso-8859-1", 28591)]
    public void GivenADeclaredAlias_WhenEncoded_ThenTheStandardNameIsDeclaredAndTheCharsetAndTheBytesMatchIt(
        string alias, string standardName, int codePage)
    {
        string document = $"<?xml version=\"1.0\" encoding=\"{alias}\"?>" + Body;
        string rewritten = $"<?xml version=\"1.0\" encoding=\"{standardName}\"?>" + Body;
        Encoding encoding = Encoding.GetEncoding(codePage);

        EncodedTemplate encoded = TemplateXmlEncoding.Encode(document);

        encoded.Charset.ShouldBe(standardName);
        encoded.Bytes.ToArray().ShouldBe([.. encoding.GetPreamble(), .. encoding.GetBytes(rewritten)]);
        Decoded(encoded).ShouldBe(rewritten);
    }

    [Fact]
    public void GivenAnIso88591DeclarationAndEncodableText_WhenEncoded_ThenOneByteCharactersAndAMatchingCharset()
    {
        string document = "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>" + Body;

        EncodedTemplate encoded = TemplateXmlEncoding.Encode(document);

        encoded.Charset.ShouldBe("ISO-8859-1");
        encoded.Bytes.ToArray().ShouldBe(Encoding.Latin1.GetBytes(document));
        encoded.Bytes.ToArray().ShouldContain((byte)0xE9);
        Decoded(encoded).ShouldBe(document);
    }

    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>", "\u20ac")]
    [InlineData("<?xml version=\"1.0\" encoding=\"us-ascii\"?>", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>", "\u00e9")]
    [InlineData("<?xml version=\"1.0\" encoding=\"x-unknown\"?>", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>", "")]
    [InlineData("<?xml version='1.0' encoding='x-unknown' standalone='no'?>", "<?xml version='1.0' encoding='UTF-8' standalone='no'?>", "")]
    [InlineData("<?xml version=\"1.0\" encoding=\"utf-7\"?>", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>", "")]
    public void GivenADeclaredEncodingThatIsUnsupportedOrCannotEncodeTheText_WhenEncoded_ThenTheDeclarationIsRewrittenToUtf8(
        string declaration, string rewritten, string extra)
    {
        EncodedTemplate encoded = TemplateXmlEncoding.Encode(declaration + Body + extra);

        encoded.Charset.ShouldBe("utf-8");
        Decoded(encoded).ShouldBe(rewritten + Body + extra);
    }

    // Facts, not theory data: a lone surrogate does not survive xUnit's theory-data serialization (it arrives as U+FFFD).
    [Fact]
    public void GivenATextWithAnUnpairedSurrogate_WhenEncoded_ThenThrowsTheFixedStoredTemplateFailureRatherThanReplacingIt() =>
        ShouldBeUnencodable("<template>secret\uD800</template>");

    [Fact]
    public void GivenADeclaredLatin1TextWithAnUnpairedSurrogate_WhenEncoded_ThenThrowsTheFixedStoredTemplateFailureRatherThanFallingBackToUtf8() =>
        ShouldBeUnencodable("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><template>secret\uDC00</template>");

    private static void ShouldBeUnencodable(string text)
    {
        StoredTemplateUnencodableException thrown = Should.Throw<StoredTemplateUnencodableException>(() => TemplateXmlEncoding.Encode(text));

        thrown.Message.ShouldBe("A stored operational template has text no character encoding can write.");
        thrown.InnerException.ShouldBeNull();
        thrown.ToString().ShouldNotContain("secret");
    }

    private static string Decode(byte[] bytes, string contentType)
    {
        TemplateXmlEncoding.TryDecode(bytes, contentType, out string? text, out string? error).ShouldBeTrue(error);

        return text!;
    }

    // Decodes as a client does: by the charset, with a leading byte order mark consumed rather than read as text.
    private static string Decoded(EncodedTemplate encoded)
    {
        using var reader = new StreamReader(new MemoryStream(encoded.Bytes.ToArray()), Encoding.GetEncoding(encoded.Charset), detectEncodingFromByteOrderMarks: true);

        return reader.ReadToEnd();
    }
}
