// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.IO.Compression;
using System.Text;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>DV_MULTIMEDIA against FHIR <c>Attachment</c> (IG mapping <c>dv-multimedia-to-attachment</c>), R4 first and R5 where the output differs.</summary>
public class DataTypeConverterMultimediaTests
{
    private const string Mapping = "dv-multimedia-to-attachment#";
    private const string ThumbnailUrl = "http://hl7.org/fhir/StructureDefinition/attachment-thumbnail";
    private const string AlternateHashUrl = "http://hl7.org/fhir/StructureDefinition/alternate-hash";
    private const string HelloBase64 = "aGVsbG8gd29ybGQ=";

    private static readonly ConversionOptions R5 = ConversionOptions.Default with { FhirVersion = FhirVersion.R5 };

    private readonly DataTypeConverter _converter = new();

    private static CodePhrase Phrase(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    private static DvMultimedia Media(string mediaType = "image/png", int size = 20416) =>
        new() { MediaType = Phrase("IANA_media-types", mediaType), Size = size };

    private static byte[] Compress(string text, Func<Stream, Stream> wrap)
    {
        using var output = new MemoryStream();
        using (var stream = wrap(output))
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
        }

        return output.ToArray();
    }

    // ---- DV_MULTIMEDIA -> Attachment ----------------------------------------------------------

    [Fact]
    public void GivenUriMediaAndAlternateText_WhenToFhirR4_ThenSizeIsAJsonNumber()
    {
        var dv = Media();
        dv.Uri = new DvUri { Value = "https://example.org/images/chest-xray.png" };
        dv.AlternateText = "Chest X-ray, PA view";

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossless(
            "Attachment",
            """{"contentType":"image/png","url":"https://example.org/images/chest-xray.png","size":20416,"title":"Chest X-ray, PA view"}""");
    }

    [Fact]
    public void GivenUriMediaAndAlternateText_WhenToFhirR5_ThenSizeIsAJsonString()
    {
        var dv = Media();
        dv.Uri = new DvUri { Value = "https://example.org/images/chest-xray.png" };
        dv.AlternateText = "Chest X-ray, PA view";

        var result = _converter.ToFhir(dv, "Attachment", R5);

        result.ShouldBeLossless(
            "Attachment",
            """{"contentType":"image/png","url":"https://example.org/images/chest-xray.png","size":"20416","title":"Chest X-ray, PA view"}""");
        result.Value!.FhirVersion.ShouldBe(FhirVersion.R5);
    }

    [Fact]
    public void GivenInlineData_WhenToFhir_ThenBase64Data()
    {
        var dv = Media();
        dv.Data = Convert.FromBase64String("iVBORw0KGgo=");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossless("Attachment", """{"contentType":"image/png","data":"iVBORw0KGgo=","size":20416}""");
    }

    [Fact]
    public void GivenZeroSize_WhenToFhir_ThenZeroIsCarried()
    {
        var result = _converter.ToFhir(Media(size: 0), "Attachment", ConversionOptions.Default);

        result.ShouldBeLossless("Attachment", """{"contentType":"image/png","size":0}""");
    }

    [Fact]
    public void GivenNegativeSize_WhenToFhir_ThenUnmapped()
    {
        var result = _converter.ToFhir(Media(size: -1), "Attachment", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_MULTIMEDIA.size", Mapping + "dv-multimedia.size"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GivenMissingMediaType_WhenToFhir_ThenUnmapped(string? code)
    {
        var dv = new DvMultimedia { MediaType = code is null ? null : Phrase("IANA_media-types", code), Size = 1 };

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_MULTIMEDIA.media_type", Mapping + "dv-multimedia.media_type"));
    }

    [Fact]
    public void GivenCharset_WhenToFhir_ThenMimeCharsetParameter()
    {
        var dv = Media("text/plain");
        dv.Charset = Phrase("IANA_character-sets", "UTF-8");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossless("Attachment", """{"contentType":"text/plain; charset=UTF-8","size":20416}""");
    }

    private static CodePhrase WithTerm(CodePhrase phrase, string term)
    {
        phrase.PreferredTerm = term;
        return phrase;
    }

    [Fact]
    public void GivenMediaTypePreferredTerm_WhenToFhir_ThenDroppedTermIsReported()
    {
        var dv = Media();
        WithTerm(dv.MediaType!, "PNG image");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"image/png","size":20416}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.media_type.preferred_term", Mapping + "dv-multimedia.media_type"));
    }

    [Fact]
    public void GivenCharsetPreferredTerm_WhenToFhir_ThenDroppedTermIsReported()
    {
        var dv = Media("text/plain");
        dv.Charset = WithTerm(Phrase("IANA_character-sets", "UTF-8"), "Unicode");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"text/plain; charset=UTF-8","size":20416}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.charset.preferred_term", Mapping + "dv-multimedia.charset"));
    }

    [Fact]
    public void GivenSha1AlgorithmPreferredTerm_WhenToFhir_ThenDroppedTermIsReported()
    {
        var dv = Media();
        dv.IntegrityCheck = [1, 2, 3];
        dv.IntegrityCheckAlgorithm = WithTerm(Phrase("openehr", "SHA-1"), "Secure Hash 1");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"image/png","size":20416,"hash":"AQID"}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.integrity_check_algorithm.preferred_term", Mapping + "dv-multimedia.integrity_check_algorithm"));
    }

    [Fact]
    public void GivenAlternateHashAlgorithmPreferredTerm_WhenToFhir_ThenDroppedTermIsReported()
    {
        var dv = Media();
        dv.IntegrityCheck = [1, 2, 3];
        dv.IntegrityCheckAlgorithm = WithTerm(Phrase("openehr", "SHA-256"), "Secure Hash 256");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.integrity_check_algorithm.preferred_term", Mapping + "dv-multimedia.integrity_check_algorithm"));
    }

    [Fact]
    public void GivenThumbnailMediaTypePreferredTerm_WhenToFhir_ThenReportedAtThumbnailPath()
    {
        var dv = Media();
        dv.Thumbnail = Media("image/jpeg");
        WithTerm(dv.Thumbnail.MediaType!, "JPEG image");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.thumbnail.media_type.preferred_term", Mapping + "dv-multimedia.media_type"));
    }

    [Fact]
    public void GivenPreferredTermsOnFieldsThatAreAlreadyDropped_WhenToFhir_ThenNoDuplicateTermIssues()
    {
        var dv = new DvMultimedia { MediaType = WithTerm(Phrase("IANA_media-types", "text/plain"), "Text"), Size = 1 };
        dv.Charset = WithTerm(Phrase("IANA_character-sets", ""), "Unicode");
        dv.IntegrityCheck = [1, 2, 3];
        dv.IntegrityCheckAlgorithm = WithTerm(Phrase("openehr", "MD5"), "Message Digest 5");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldHaveIssues(
            Warning("DV_MULTIMEDIA.media_type.preferred_term", Mapping + "dv-multimedia.media_type"),
            Warning("DV_MULTIMEDIA.charset", Mapping + "dv-multimedia.charset"),
            Warning("DV_MULTIMEDIA.integrity_check_algorithm", Mapping + "dv-multimedia.integrity_check_algorithm"));
    }

    [Fact]
    public void GivenPreferredTermsOnFailedOrDroppedAlgorithm_WhenToFhir_ThenNoDuplicateTermIssues()
    {
        var failed = new DvMultimedia { MediaType = WithTerm(Phrase("IANA_media-types", ""), "None"), Size = 1 };
        var noCheck = Media();
        noCheck.IntegrityCheckAlgorithm = WithTerm(Phrase("openehr", "SHA-1"), "Secure Hash 1");
        var compressed = Media("text/plain", size: 11);
        compressed.Data = Compress("hello world", s => new GZipStream(s, CompressionMode.Compress));
        compressed.CompressionAlgorithm = Phrase("openehr", "gzip");
        compressed.IntegrityCheck = [1, 2, 3];
        compressed.IntegrityCheckAlgorithm = WithTerm(Phrase("openehr", "SHA-1"), "Secure Hash 1");

        _converter.ToFhir(failed, "Attachment", ConversionOptions.Default)
            .ShouldHaveIssues(Fatal("DV_MULTIMEDIA.media_type", Mapping + "dv-multimedia.media_type"));
        _converter.ToFhir(noCheck, "Attachment", ConversionOptions.Default)
            .ShouldHaveIssues(Warning("DV_MULTIMEDIA.integrity_check_algorithm", Mapping + "dv-multimedia.integrity_check_algorithm"));
        _converter.ToFhir(compressed, "Attachment", ConversionOptions.Default)
            .ShouldHaveIssues(
                Warning("DV_MULTIMEDIA.data[compressed]", Mapping + "dv-multimedia.data.compressed"),
                Warning("DV_MULTIMEDIA.integrity_check[decompressed]", Mapping + "dv-multimedia.integrity_check.decompressed"),
                Warning("DV_MULTIMEDIA.integrity_check_algorithm[decompressed]", Mapping + "dv-multimedia.integrity_check_algorithm.decompressed"));
    }

    [Fact]
    public void GivenPlainTextUri_WhenToFhir_ThenUrlIsPercentEncodedAndReported()
    {
        var dv = Media();
        dv.Uri = new DvUri { Value = "https://example.org/a b.png" };

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"image/png","url":"https://example.org/a%20b.png","size":20416}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.uri[plain-text]", Mapping + "dv-multimedia.uri.plain-text"));
    }

    [Fact]
    public void GivenEmptyUri_WhenToFhir_ThenUnmapped()
    {
        var dv = Media();
        dv.Uri = new DvUri { Value = "" };

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_MULTIMEDIA.uri", Mapping + "dv-multimedia.uri"));
    }

    [Fact]
    public void GivenSha1IntegrityCheck_WhenToFhir_ThenHash()
    {
        var dv = Media();
        dv.IntegrityCheck = [1, 2, 3];
        dv.IntegrityCheckAlgorithm = Phrase("openehr", "SHA-1");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossless("Attachment", """{"contentType":"image/png","size":20416,"hash":"AQID"}""");
    }

    [Fact]
    public void GivenSha256IntegrityCheck_WhenToFhir_ThenAlternateHashExtension()
    {
        var dv = Media();
        dv.IntegrityCheck = [1, 2, 3];
        dv.IntegrityCheckAlgorithm = Phrase("openehr", "SHA-256");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossless(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{AlternateHashUrl}}}","extension":[
               {"url":"algorithm","valueCoding":{"system":"http://hl7.org/fhir/CodeSystem/integrity-check-algorithms","code":"SHA-256"}},
               {"url":"hash","valueString":"AQID"}]}],
             "contentType":"image/png","size":20416}
            """);
    }

    [Fact]
    public void GivenIntegrityCheckWithoutAlgorithm_WhenToFhir_ThenNotCarriedAndReported()
    {
        var dv = Media();
        dv.IntegrityCheck = [1, 2, 3];

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"image/png","size":20416}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.integrity_check[no-algorithm]", Mapping + "dv-multimedia.integrity_check.no-algorithm"));
    }

    [Fact]
    public void GivenIntegrityCheckWithUnknownAlgorithm_WhenToFhir_ThenNotCarriedAndReported()
    {
        var dv = Media();
        dv.IntegrityCheck = [1, 2, 3];
        dv.IntegrityCheckAlgorithm = Phrase("openehr", "MD5");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"image/png","size":20416}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.integrity_check_algorithm", Mapping + "dv-multimedia.integrity_check_algorithm"));
    }

    [Fact]
    public void GivenAlgorithmWithoutIntegrityCheck_WhenToFhir_ThenAlgorithmIsReported()
    {
        var dv = Media();
        dv.IntegrityCheckAlgorithm = Phrase("openehr", "SHA-1");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"image/png","size":20416}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.integrity_check_algorithm", Mapping + "dv-multimedia.integrity_check_algorithm"));
    }

    public static TheoryData<string, Func<Stream, Stream>> CompressionAlgorithms => new()
    {
        { "gzip", s => new GZipStream(s, CompressionMode.Compress) },
        { "zlib", s => new ZLibStream(s, CompressionMode.Compress) },
        { "deflate", s => new DeflateStream(s, CompressionMode.Compress) },
    };

    [Theory]
    [MemberData(nameof(CompressionAlgorithms))]
    public void GivenCompressedData_WhenToFhir_ThenDecompressedAndReported(string algorithm, Func<Stream, Stream> wrap)
    {
        var dv = Media("text/plain", size: 11);
        dv.Data = Compress("hello world", wrap);
        dv.CompressionAlgorithm = Phrase("openehr", algorithm);

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", $$"""{"contentType":"text/plain","data":"{{HelloBase64}}","size":11}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.data[compressed]", Mapping + "dv-multimedia.data.compressed"));
    }

    [Fact]
    public void GivenCompressedDataWithOtherStatedSize_WhenToFhir_ThenSizeIsTheDecompressedLengthAndReported()
    {
        var dv = Media("text/plain", size: 999);
        dv.Data = Compress("hello world", s => new GZipStream(s, CompressionMode.Compress));
        dv.CompressionAlgorithm = Phrase("openehr", "gzip");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", $$"""{"contentType":"text/plain","data":"{{HelloBase64}}","size":11}""");
        result.ShouldHaveIssues(
            Warning("DV_MULTIMEDIA.data[compressed]", Mapping + "dv-multimedia.data.compressed"),
            Warning("DV_MULTIMEDIA.size[decompressed]", Mapping + "dv-multimedia.size.decompressed"));
    }

    [Fact]
    public void GivenCompressedDataWithIntegrityCheck_WhenToFhir_ThenCheckAndAlgorithmAreNotCarried()
    {
        var dv = Media("text/plain", size: 11);
        dv.Data = Compress("hello world", s => new GZipStream(s, CompressionMode.Compress));
        dv.CompressionAlgorithm = Phrase("openehr", "gzip");
        dv.IntegrityCheck = [1, 2, 3];
        dv.IntegrityCheckAlgorithm = Phrase("openehr", "SHA-1");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", $$"""{"contentType":"text/plain","data":"{{HelloBase64}}","size":11}""");
        result.ShouldHaveIssues(
            Warning("DV_MULTIMEDIA.data[compressed]", Mapping + "dv-multimedia.data.compressed"),
            Warning("DV_MULTIMEDIA.integrity_check[decompressed]", Mapping + "dv-multimedia.integrity_check.decompressed"),
            Warning("DV_MULTIMEDIA.integrity_check_algorithm[decompressed]", Mapping + "dv-multimedia.integrity_check_algorithm.decompressed"));
    }

    [Theory]
    [InlineData("compress")]
    [InlineData("other")]
    public void GivenAlgorithmThatCannotBeDecompressed_WhenToFhir_ThenUnmapped(string algorithm)
    {
        var dv = Media();
        dv.Data = [1, 2, 3];
        dv.CompressionAlgorithm = Phrase("openehr", algorithm);

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_MULTIMEDIA.compression_algorithm[not-decompressible]", Mapping + "dv-multimedia.compression_algorithm.not-decompressible"));
    }

    [Fact]
    public void GivenDataThatIsNotValidGzip_WhenToFhir_ThenUnmapped()
    {
        var dv = Media();
        dv.Data = [1, 2, 3, 4, 5];
        dv.CompressionAlgorithm = Phrase("openehr", "gzip");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_MULTIMEDIA.compression_algorithm[not-decompressible]", Mapping + "dv-multimedia.compression_algorithm.not-decompressible"));
    }

    [Fact]
    public void GivenCompressedContentHeldAtUri_WhenToFhir_ThenUnmapped()
    {
        var dv = Media();
        dv.Uri = new DvUri { Value = "https://example.org/a.gz" };
        dv.CompressionAlgorithm = Phrase("openehr", "gzip");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_MULTIMEDIA.compression_algorithm[not-decompressible]", Mapping + "dv-multimedia.compression_algorithm.not-decompressible"));
    }

    [Fact]
    public void GivenThumbnail_WhenToFhir_ThenAttachmentThumbnailExtension()
    {
        var dv = Media();
        dv.Thumbnail = Media("image/jpeg", size: 512);

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossless(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{ThumbnailUrl}}}","valueAttachment":{"contentType":"image/jpeg","size":512}}],
             "contentType":"image/png","size":20416}
            """);
    }

    [Fact]
    public void GivenThumbnailInR5_WhenToFhir_ThenThumbnailSizeIsAlsoAString()
    {
        var dv = Media();
        dv.Thumbnail = Media("image/jpeg", size: 512);

        var result = _converter.ToFhir(dv, "Attachment", R5);

        result.ShouldBeLossless(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{ThumbnailUrl}}}","valueAttachment":{"contentType":"image/jpeg","size":"512"}}],
             "contentType":"image/png","size":"20416"}
            """);
    }

    [Fact]
    public void GivenThumbnailThatCannotConvert_WhenToFhir_ThenParentConvertsAndThumbnailIsReported()
    {
        var dv = Media();
        dv.Thumbnail = new DvMultimedia { Size = 512 };

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"image/png","size":20416}""");
        result.ShouldHaveIssues(
            Warning("DV_MULTIMEDIA.thumbnail[not-convertible]", Mapping + "dv-multimedia.thumbnail.not-convertible"),
            Warning("DV_MULTIMEDIA.thumbnail.media_type", Mapping + "dv-multimedia.media_type"));
        result.Issues.ShouldNotContain(issue => issue.Severity == ConversionIssueSeverity.Fatal);
    }

    [Fact]
    public void GivenThumbnailWithItsOwnDrops_WhenToFhir_ThenDropsAreReportedWithTheParent()
    {
        var dv = Media();
        var thumbnail = Media("image/jpeg", size: 512);
        thumbnail.Uri = new DvUri { Value = "https://example.org/t b.jpg" };
        dv.Thumbnail = thumbnail;

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.thumbnail.uri[plain-text]", Mapping + "dv-multimedia.uri.plain-text"));
    }

    [Fact]
    public void GivenLanguage_WhenToFhir_ThenBareCodeAndTerminologyIdIsReported()
    {
        var dv = Media("audio/mpeg");
        dv.Language = Phrase("ISO_639-1", "en");

        var result = _converter.ToFhir(dv, "Attachment", ConversionOptions.Default);

        result.ShouldBeLossy("Attachment", """{"contentType":"audio/mpeg","language":"en","size":20416}""");
        result.ShouldHaveIssues(Warning("DV_MULTIMEDIA.language.terminology_id", Mapping + "dv-encapsulated.language"));
    }

    [Fact]
    public void GivenNonMultimediaTarget_WhenToFhir_ThenNoMapping()
    {
        _converter.ToFhir(Media(), "string", ConversionOptions.Default).ShouldBeUnmapped();
    }

    // ---- Attachment -> DV_MULTIMEDIA ----------------------------------------------------------

    [Fact]
    public void GivenUrlAttachmentWithStringSize_WhenToOpenEhrR5_ThenLosslessDvMultimedia()
    {
        var source = FhirOf(
            "Attachment",
            """{"contentType":"image/png","url":"https://example.org/images/chest-xray.png","size":"20416","title":"Chest X-ray, PA view"}""",
            FhirVersion.R5);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", R5);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvMultimedia>();
        dv.MediaType.ShouldNotBeNull().CodeString.ShouldBe("image/png");
        dv.MediaType.TerminologyId!.Value.ShouldBe("IANA_media-types");
        dv.Size.ShouldBe(20416);
        dv.Uri.ShouldNotBeNull().Value.ShouldBe("https://example.org/images/chest-xray.png");
        dv.AlternateText.ShouldBe("Chest X-ray, PA view");
    }

    [Fact]
    public void GivenNumericSize_WhenToOpenEhrR4_ThenLossless()
    {
        var source = FhirOf("Attachment", """{"contentType":"image/png","data":"iVBORw0KGgo=","size":20416}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvMultimedia>();
        dv.Size.ShouldBe(20416);
        dv.Data.ShouldBe(Convert.FromBase64String("iVBORw0KGgo="));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("2147483647", int.MaxValue)]
    public void GivenSizeAtTheBoundaries_WhenToOpenEhr_ThenCarried(string size, int expected)
    {
        var source = FhirOf("Attachment", $$"""{"contentType":"image/png","size":"{{size}}"}""", FhirVersion.R5);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", R5);

        result.Value.ShouldBeOfType<DvMultimedia>().Size.ShouldBe(expected);
    }

    [Theory]
    [InlineData("\"4294967296\"")]
    [InlineData("2147483648")]
    public void GivenSizeAboveTheRmRange_WhenToOpenEhr_ThenUnmapped(string size)
    {
        var source = FhirOf("Attachment", $$"""{"contentType":"video/mp4","size":{{size}}}""", FhirVersion.R5);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", R5);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Attachment.size[overflow]", Mapping + "fhir:attachment.size.overflow"));
    }

    [Theory]
    [InlineData("\"abc\"")]
    [InlineData("1.5")]
    [InlineData("-1")]
    [InlineData("true")]
    public void GivenSizeThatIsNotAWholeNonNegativeNumber_WhenToOpenEhr_ThenUnmapped(string size)
    {
        var source = FhirOf("Attachment", $$"""{"contentType":"video/mp4","size":{{size}}}""", FhirVersion.R5);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", R5);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Attachment.size", Mapping + "dv-multimedia.size"));
    }

    [Fact]
    public void GivenAttachmentWithoutContentTypeAndSize_WhenToOpenEhr_ThenBothMandatoryGapsAreReported()
    {
        var source = FhirOf("Attachment", """{"url":"https://example.org/x"}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Fatal("Attachment.contentType[absent]", Mapping + "dv-multimedia.media_type"),
            Fatal("Attachment.size[absent]", Mapping + "dv-multimedia.size"));
    }

    [Fact]
    public void GivenContentTypeWithCharset_WhenToOpenEhr_ThenCharsetIsSplitOut()
    {
        var source = FhirOf("Attachment", """{"contentType":"text/plain;charset=\"utf-8\"","size":3}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvMultimedia>();
        dv.MediaType.ShouldNotBeNull().CodeString.ShouldBe("text/plain");
        dv.Charset.ShouldNotBeNull().CodeString.ShouldBe("utf-8");
        dv.Charset.TerminologyId!.Value.ShouldBe("IANA_character-sets");
    }

    [Fact]
    public void GivenContentTypeWithOtherParameters_WhenToOpenEhr_ThenTheyAreReported()
    {
        var source = FhirOf("Attachment", """{"contentType":"text/plain; format=flowed; charset=UTF-8","size":3}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Attachment.contentType[parameters]", Mapping + "dv-multimedia.media_type"));
        var dv = result.Value.ShouldBeOfType<DvMultimedia>();
        dv.MediaType.ShouldNotBeNull().CodeString.ShouldBe("text/plain");
        dv.Charset.ShouldNotBeNull().CodeString.ShouldBe("UTF-8");
    }

    [Fact]
    public void GivenSha1Hash_WhenToOpenEhr_ThenIntegrityCheckWithSha1()
    {
        var source = FhirOf("Attachment", """{"contentType":"image/png","size":1,"hash":"AQID"}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvMultimedia>();
        dv.IntegrityCheck.ShouldBe([1, 2, 3]);
        dv.IntegrityCheckAlgorithm.ShouldNotBeNull().CodeString.ShouldBe("SHA-1");
        dv.IntegrityCheckAlgorithm.TerminologyId!.Value.ShouldBe("openehr");
    }

    [Fact]
    public void GivenAlternateHash_WhenToOpenEhr_ThenIntegrityCheckWithItsAlgorithm()
    {
        var source = FhirOf(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{AlternateHashUrl}}}","extension":[
               {"url":"algorithm","valueCoding":{"system":"http://hl7.org/fhir/CodeSystem/integrity-check-algorithms","code":"SHA-256"}},
               {"url":"hash","valueString":"AQID"}]}],
             "contentType":"image/png","size":1}
            """);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvMultimedia>();
        dv.IntegrityCheck.ShouldBe([1, 2, 3]);
        dv.IntegrityCheckAlgorithm.ShouldNotBeNull().CodeString.ShouldBe("SHA-256");
    }

    [Fact]
    public void GivenHashAndAlternateHash_WhenToOpenEhr_ThenAlternateWinsAndSha1IsReported()
    {
        var source = FhirOf(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{AlternateHashUrl}}}","extension":[
               {"url":"algorithm","valueCoding":{"system":"http://hl7.org/fhir/CodeSystem/integrity-check-algorithms","code":"SHA-512"}},
               {"url":"hash","valueString":"BAUG"}]}],
             "contentType":"image/png","size":1,"hash":"AQID"}
            """);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Attachment.hash[with-alternate-hash]", Mapping + "fhir:attachment.hash.with-alternate"));
        var dv = result.Value.ShouldBeOfType<DvMultimedia>();
        dv.IntegrityCheck.ShouldBe([4, 5, 6]);
        dv.IntegrityCheckAlgorithm.ShouldNotBeNull().CodeString.ShouldBe("SHA-512");
    }

    [Fact]
    public void GivenAlternateHashWithoutKnownAlgorithm_WhenToOpenEhr_ThenReportedAndNotCarried()
    {
        var source = FhirOf(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{AlternateHashUrl}}}","extension":[
               {"url":"algorithm","valueCoding":{"code":"MD5"}},{"url":"hash","valueString":"AQID"}]}],
             "contentType":"image/png","size":1}
            """);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Attachment.extension[alternate-hash]", Mapping + "dv-multimedia.integrity_check_algorithm"));
        result.Value.ShouldBeOfType<DvMultimedia>().IntegrityCheck.ShouldBeNull();
    }

    [Theory]
    [InlineData("data")]
    [InlineData("hash")]
    public void GivenMalformedBase64_WhenToOpenEhr_ThenUnmapped(string member)
    {
        var source = FhirOf("Attachment", $$"""{"contentType":"image/png","size":1,"{{member}}":"not base64!"}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldHaveSingleItem().Path.ShouldBe($"Attachment.{member}");
    }

    [Theory]
    [InlineData("pt-BR", "pt", "Attachment.language[region-subtag]")]
    public void GivenRegionalLanguageTag_WhenToOpenEhr_ThenNarrowedAndReported(string tag, string code, string path)
    {
        var source = FhirOf("Attachment", $$"""{"contentType":"audio/mpeg","language":"{{tag}}","size":1}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning(path, Mapping + "dv-encapsulated.language"));
        var language = result.Value.ShouldBeOfType<DvMultimedia>().Language.ShouldNotBeNull();
        language.CodeString.ShouldBe(code);
        language.TerminologyId!.Value.ShouldBe("ISO_639-1");
    }

    [Fact]
    public void GivenLanguageOutsideIso6391_WhenToOpenEhr_ThenNoLanguageAndReported()
    {
        var source = FhirOf("Attachment", """{"contentType":"audio/mpeg","language":"gla","size":1}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Attachment.language[outside-code-set]", Mapping + "dv-encapsulated.language"));
        result.Value.ShouldBeOfType<DvMultimedia>().Language.ShouldBeNull();
    }

    [Fact]
    public void GivenMediaDetailsInR5_WhenToOpenEhr_ThenEachUnmappedElementIsReported()
    {
        var source = FhirOf(
            "Attachment",
            """
            {"contentType":"video/mp4","language":"en","url":"https://example.org/echo.mp4","size":"1048576",
             "creation":"2026-03-01T09:00:00Z","height":1080,"width":1920,"frames":300,"duration":12.5,"pages":1}
            """,
            FhirVersion.R5);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", R5);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(
            Warning("Attachment.creation", Mapping + "fhir:attachment.creation"),
            Warning("Attachment.height", Mapping + "fhir:attachment.height"),
            Warning("Attachment.width", Mapping + "fhir:attachment.width"),
            Warning("Attachment.frames", Mapping + "fhir:attachment.frames"),
            Warning("Attachment.duration", Mapping + "fhir:attachment.duration"),
            Warning("Attachment.pages", Mapping + "fhir:attachment.pages"));
        result.Value.ShouldBeOfType<DvMultimedia>().Size.ShouldBe(1048576);
    }

    [Fact]
    public void GivenCreationAndHeightInR4_WhenToOpenEhr_ThenCreationHasItsRowAndHeightIsUnknown()
    {
        var source = FhirOf("Attachment", """{"contentType":"video/mp4","size":1,"creation":"2026-03-01","height":1080}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldHaveIssues(
            Warning("Attachment.creation", Mapping + "fhir:attachment.creation"),
            Warning("Attachment.height", null));
    }

    [Fact]
    public void GivenThumbnailExtension_WhenToOpenEhr_ThenNestedDvMultimedia()
    {
        var source = FhirOf(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{ThumbnailUrl}}}","valueAttachment":{"contentType":"image/jpeg","size":512}}],
             "contentType":"image/png","size":20416}
            """);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var thumbnail = result.Value.ShouldBeOfType<DvMultimedia>().Thumbnail.ShouldNotBeNull();
        thumbnail.MediaType.ShouldNotBeNull().CodeString.ShouldBe("image/jpeg");
        thumbnail.Size.ShouldBe(512);
    }

    [Fact]
    public void GivenSeveralThumbnails_WhenToOpenEhr_ThenFirstIsCarriedAndTheRestReported()
    {
        var source = FhirOf(
            "Attachment",
            $$$"""
            {"extension":[
               {"url":"{{{ThumbnailUrl}}}","valueAttachment":{"contentType":"image/jpeg","size":512}},
               {"url":"{{{ThumbnailUrl}}}","valueAttachment":{"contentType":"image/gif","size":99}}],
             "contentType":"image/png","size":20416}
            """);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Attachment.extension[attachment-thumbnail][additional]", Mapping + "fhir:attachment.thumbnail.additional"));
        result.Value.ShouldBeOfType<DvMultimedia>().Thumbnail.ShouldNotBeNull().MediaType!.CodeString.ShouldBe("image/jpeg");
    }

    [Fact]
    public void GivenThumbnailThatCannotBecomeDvMultimedia_WhenToOpenEhr_ThenParentConvertsAndThumbnailIsReported()
    {
        var source = FhirOf(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{ThumbnailUrl}}}","valueAttachment":{"url":"https://example.org/t.png"}}],
             "contentType":"image/png","size":20416}
            """);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(
            Warning("Attachment.extension[attachment-thumbnail][not-convertible]", Mapping + "fhir:attachment.thumbnail.not-convertible"),
            Warning("Attachment.extension[attachment-thumbnail].contentType[absent]", Mapping + "dv-multimedia.media_type"),
            Warning("Attachment.extension[attachment-thumbnail].size[absent]", Mapping + "dv-multimedia.size"));
        result.Issues.ShouldNotContain(issue => issue.Severity == ConversionIssueSeverity.Fatal);
        result.Value.ShouldBeOfType<DvMultimedia>().Thumbnail.ShouldBeNull();
    }

    [Theory]
    [InlineData("5")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void GivenAlternateHashPartWithMalformedUrl_WhenToOpenEhr_ThenReportedAndNotCarriedWithoutThrowing(string partUrl)
    {
        var source = FhirOf(
            "Attachment",
            $$$"""
            {"extension":[{"url":"{{{AlternateHashUrl}}}","extension":[
               {"url":{{{partUrl}}},"valueCoding":{"code":"SHA-256"}},{"url":"hash","valueString":"AQID"}]}],
             "contentType":"image/png","size":1}
            """);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Attachment.extension[alternate-hash]", Mapping + "dv-multimedia.integrity_check_algorithm"));
        result.Value.ShouldBeOfType<DvMultimedia>().IntegrityCheck.ShouldBeNull();
    }

    [Fact]
    public void GivenIsThumbnailExtension_WhenToOpenEhr_ThenReported()
    {
        var source = FhirOf(
            "Attachment",
            """
            {"extension":[{"url":"http://hl7.org/fhir/StructureDefinition/attachment-isThumbnail","valueBoolean":true}],
             "contentType":"image/png","size":1}
            """);

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Attachment.extension[attachment-isThumbnail]", Mapping + "fhir:attachment.isthumbnail"));
    }

    [Fact]
    public void GivenUnknownExtensionAndMember_WhenToOpenEhr_ThenReportedWithoutLedgerRows()
    {
        var source = FhirOf(
            "Attachment",
            """{"extension":[{"url":"urn:x","valueString":"y"}],"contentType":"image/png","size":1,"id":"a1"}""");

        var result = _converter.ToOpenEhr(source, "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Attachment.extension[urn:x]", null), Warning("Attachment.id", null));
    }

    [Fact]
    public void GivenAttachmentThatIsNotAnObject_WhenToOpenEhr_ThenUnmapped()
    {
        var result = _converter.ToOpenEhr(FhirOf("Attachment", "\"x\""), "DV_MULTIMEDIA", ConversionOptions.Default);

        result.ShouldBeUnmapped();
    }

    [Fact]
    public void GivenDvMultimediaRoundTrip_WhenConvertedInR5_ThenTheSameFieldsReturn()
    {
        var dv = Media("text/plain");
        dv.Charset = Phrase("IANA_character-sets", "UTF-8");
        dv.Data = [1, 2, 3];
        dv.AlternateText = "note";
        dv.IntegrityCheck = [9, 9];
        dv.IntegrityCheckAlgorithm = Phrase("openehr", "SHA-384");

        var fhir = _converter.ToFhir(dv, "Attachment", R5).Value.ShouldNotBeNull();
        var back = _converter.ToOpenEhr(fhir, "DV_MULTIMEDIA", R5).Value.ShouldBeOfType<DvMultimedia>();

        back.MediaType!.CodeString.ShouldBe("text/plain");
        back.Charset!.CodeString.ShouldBe("UTF-8");
        back.Data.ShouldBe([1, 2, 3]);
        back.Size.ShouldBe(20416);
        back.AlternateText.ShouldBe("note");
        back.IntegrityCheck.ShouldBe([9, 9]);
        back.IntegrityCheckAlgorithm!.CodeString.ShouldBe("SHA-384");
    }
}
