// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using static Ignixa.OpenEhr.Sdt.Tests.Values.SdtTextValueTests;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>Parsable and multimedia values: canonical base64 bounded before decoding, fixed terminologies, the thumbnail.</summary>
public class SdtEncapsulatedValueTests
{
    private const string InvalidValue = "invalid-value";
    private const string InvalidValueMessage = "Invalid field value.";

    [Fact]
    public void GivenParsableValueAndFormalism_WhenRead_ThenBoth() =>
        Read("parsable", """{ "|value": "1x daily", "|formalism": "timing", "/_charset|code": "UTF-8", "/_charset|terminology": "IANA_character-sets" }""").Json()
            .ShouldBe("""{"_type":"DV_PARSABLE","charset":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_character-sets"},"code_string":"UTF-8"},"value":"1x daily","formalism":"timing"}""");

    [Fact]
    public void GivenBareParsable_WhenRead_ThenItIsTheValue() =>
        Read("parsable", """{ "": "x", "|formalism": "f" }""").Json().ShouldBe("""{"_type":"DV_PARSABLE","value":"x","formalism":"f"}""");

    [Fact]
    public void GivenBareParsableAndValue_WhenStaged_ThenTheyAreOneSlot() =>
        Read("parsable", """{ "": "x", "|value": "y" }""").Refused().Code.ShouldBe("duplicate-field");

    [Theory]
    [InlineData("""{ "|formalism": "f" }""", 0)]
    [InlineData("""{ "": "x" }""", 0)]
    [InlineData("""{ "|value": "x", "/_language|code": "en", "/_language|terminology": "ISO_639-1" }""", 2)]
    public void GivenParsableWithoutValueOrFormalism_WhenRead_ThenMissingRequired(string fields, int ordinal) =>
        Read("parsable", fields).Refused().ShouldBe(Issue("missing-required", "Required field missing.", ordinal));

    [Theory]
    [MemberData(nameof(PartialParsables))]
    public void GivenParsableWithoutValueOrFormalism_WhenWritten_ThenItNeedsAFragmentAndRoundTrips(DvParsable parsable)
    {
        Write("parsable", parsable).RequiresFragment.ShouldBeTrue();
        RoundTrip("parsable", parsable).ShouldBe(["|raw"]);
    }

    public static TheoryData<DvParsable> PartialParsables() => [new DvParsable { Value = "x" }, new DvParsable { Formalism = "f" }];

    [Fact]
    public void GivenParsableWithLanguage_WhenRoundTripped_ThenValueFormalismAndLanguageAreEmitted() =>
        RoundTrip("parsable", new DvParsable { Value = "x", Formalism = "text/plain", Language = Phrase("ISO_639-1", "en") })
            .ShouldBe(["|value \"x\"", "|formalism \"text/plain\"", "/_language|code \"en\"", "/_language|terminology \"ISO_639-1\""]);

    [Fact]
    public void GivenAllMultimediaParts_WhenRead_ThenEachIsSet() =>
        Read("multimedia", """
            {
              "": "http://x/a.png",
              "|mediatype": "image/png",
              "|size": 0,
              "|alternatetext": "",
              "|data": "AAEC/w==",
              "|compression_algorithm": "zlib",
              "|integrity_check_algorithm": "SHA-1",
              "|integrity_check": "",
              "/_thumbnail|mediatype": "image/png",
              "/_thumbnail|size": 3,
              "/_thumbnail|data": "AAEC",
              "/_language|code": "en",
              "/_language|terminology": "ISO_639-1"
            }
            """).Json().ShouldBe(
            """{"_type":"DV_MULTIMEDIA","language":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"},"code_string":"en"},"alternate_text":"","uri":{"_type":"DV_URI","value":"http://x/a.png"},"data":"AAEC/w==","""
            + "\"media_type\":" + """{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_media-types"},"code_string":"image/png"},"compression_algorithm":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"zlib"},"""
            + "\"integrity_check_algorithm\":" + """{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"SHA-1"},"thumbnail":{"_type":"DV_MULTIMEDIA","data":"AAEC","media_type":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_media-types"},"code_string":"image/png"},"size":3},"size":0}""");

    [Fact]
    public void GivenMultimediaWithoutSize_WhenRead_ThenMissingRequired() =>
        Read("multimedia", """{ "|mediatype": "image/png" }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 0));

    [Fact]
    public void GivenMultimediaWithoutMediaType_WhenRead_ThenMissingRequired() =>
        Read("multimedia", """{ "": "http://x", "|size": 1 }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 1));

    [Fact]
    public void GivenMultimediaWithoutMediaType_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        var multimedia = new DvMultimedia { Uri = new DvUri { Value = "http://x" }, Size = 1 };
        Write("multimedia", multimedia).RequiresFragment.ShouldBeTrue();
        RoundTrip("multimedia", multimedia).ShouldBe(["|raw"]);
    }

    [Theory]
    [InlineData("QUJD RA==")]
    [InlineData("QUJDRA")]
    [InlineData("QR==")]
    [InlineData("-_8=")]
    [InlineData("QUJ=RA==")]
    [InlineData("====")]
    [InlineData("QUJD\nRA==")]
    public void GivenDataThatIsNotCanonicalBase64_WhenRead_ThenInvalidValue(string data) =>
        Read("multimedia", $$"""{ "|size": 1, "|data": {{JsonSerializer.Serialize(data)}}, "|mediatype": "image/png" }""").Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, 1));

    [Fact]
    public void GivenBase64WithJsonEscapes_WhenRead_ThenTheDecodedTextIsChecked() =>
        Read("multimedia", """{ "|size": 2, "|data": "AA\u0045=", "|mediatype": "image/png" }""").Json()
            .ShouldBe("""{"_type":"DV_MULTIMEDIA","data":"AAE=","media_type":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_media-types"},"code_string":"image/png"},"size":2}""");

    [Fact]
    public void GivenMultimediaWithThumbnailAndOctets_WhenRoundTripped_ThenBase64IsCanonical() =>
        RoundTrip("multimedia", new DvMultimedia
        {
            Uri = new DvUri { Value = "http://x" },
            MediaType = Phrase("IANA_media-types", "image/png"),
            Size = 4,
            Data = [0, 1, 2, 255],
            IntegrityCheck = [],
            IntegrityCheckAlgorithm = Phrase("openehr", "SHA-256"),
            Thumbnail = new DvMultimedia { MediaType = Phrase("IANA_media-types", "image/png"), Size = 0 },
        }).ShouldBe(
        [
            " \"http://x\"",
            "|mediatype \"image/png\"",
            "|size 4",
            "|data \"AAEC/w==\"",
            "|integrity_check_algorithm \"SHA-256\"",
            "|integrity_check \"\"",
            "/_thumbnail|mediatype \"image/png\"",
            "/_thumbnail|size 0",
        ]);

    [Theory]
    [MemberData(nameof(RicherMultimedia))]
    public void GivenMultimediaWithARicherUriOrCode_WhenRoundTripped_ThenItIsAFragment(DvMultimedia multimedia)
    {
        Write("multimedia", multimedia).RequiresFragment.ShouldBeTrue();
        RoundTrip("multimedia", multimedia).ShouldBe(["|raw"]);
    }

    public static TheoryData<DvMultimedia> RicherMultimedia() =>
    [
        new DvMultimedia { Size = 1, MediaType = Phrase("IANA_media-types", "image/png"), Uri = new DvEhrUri { Value = "ehr://x" } },
        new DvMultimedia { Size = 1, MediaType = Phrase("other", "image/png") },
        new DvMultimedia { Size = 1, MediaType = Phrase("IANA_media-types", "image/png", "PNG") },
        new DvMultimedia { Size = 1, MediaType = Phrase("IANA_media-types", "image/png"), CompressionAlgorithm = Phrase("local", "zip") },
    ];

    [Fact]
    public void GivenThumbnailChainDeeperThanTheDepthLimit_WhenWritten_ThenDepthLimit()
    {
        var multimedia = new DvMultimedia { Size = 1, MediaType = Phrase("IANA_media-types", "image/png") };
        multimedia.Thumbnail = multimedia;
        Should.Throw<Formats.Fields.SdtRefusalException>(() => Write("multimedia", multimedia, options: new SdtFormatOptions { MaxDepth = 4 }))
            .Issue.ShouldBe(new SdtIssue("/", "depth-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenDataAtTheValueLimit_WhenRead_ThenNeedPassesAndNeedMinusOneIsRefused()
    {
        string data = Convert.ToBase64String(new byte[300]);
        int need = data.Length + 2;
        Read("multimedia", $$"""{ "|size": 300, "|data": "{{data}}", "|mediatype": "image/png" }""", new SdtFormatOptions { MaxValueBytes = need }).Issue.ShouldBeNull();
        Read("multimedia", $$"""{ "|size": 300, "|data": "{{data}}", "|mediatype": "image/png" }""", new SdtFormatOptions { MaxValueBytes = need - 1 }).Refused()
            .ShouldBe(new SdtIssue("/", "value-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit, null, 1));
    }

    [Fact]
    public void GivenInvalidBase64OfDoubleTheSize_WhenRead_ThenTheRefusalAllocatesNoCopyOfIt()
    {
        long small = RefusalAllocation(1 << 20);
        long large = RefusalAllocation(2 << 20);
        (large - small).ShouldBeLessThan(16 * 1024);
        small.ShouldBeLessThan(256 * 1024);
    }

    private static long RefusalAllocation(int length)
    {
        string flat = $$"""{ "{{ValueBox.Root}}multimedia|size": 1, "{{ValueBox.Root}}multimedia|data": "{{new string('A', length - 4)}}AA!=", "{{ValueBox.Root}}multimedia|mediatype": "image/png" }""";
        using JsonDocument document = JsonDocument.Parse(flat);
        _ = ReadParsed("multimedia", document.RootElement, null, null, ValueBox.Template, null, SdtStaging.Flat);
        long before = GC.GetAllocatedBytesForCurrentThread();
        ValueRead read = ReadParsed("multimedia", document.RootElement, null, null, ValueBox.Template, null, SdtStaging.Flat);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        read.Refused().Code.ShouldBe(InvalidValue);
        return allocated;
    }
}
