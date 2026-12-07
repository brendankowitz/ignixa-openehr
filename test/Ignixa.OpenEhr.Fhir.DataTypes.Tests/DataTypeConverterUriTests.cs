// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>DV_URI and DV_EHR_URI against the FHIR uri, url, canonical, oid and uuid primitives (IG mapping <c>dv-uri-to-uri</c>).</summary>
public class DataTypeConverterUriTests
{
    private const string Mapping = "dv-uri-to-uri#";

    private readonly DataTypeConverter _converter = new();

    [Fact]
    public void GivenWebAddress_WhenToFhirUri_ThenLosslessString()
    {
        var result = _converter.ToFhir(new DvUri { Value = "https://example.org/guideline/anaemia" }, "uri", ConversionOptions.Default);

        result.ShouldBeLossless("uri", "\"https://example.org/guideline/anaemia\"");
    }

    [Fact]
    public void GivenEhrUri_WhenToFhirUri_ThenLosslessString()
    {
        var dv = new DvEhrUri { Value = "ehr://8f3c6b1e-1e5a-4a6b-9a3e-2b6f0c1d4e77/compositions/1" };

        var result = _converter.ToFhir(dv, "uri", ConversionOptions.Default);

        result.ShouldBeLossless("uri", "\"ehr://8f3c6b1e-1e5a-4a6b-9a3e-2b6f0c1d4e77/compositions/1\"");
    }

    [Theory]
    [InlineData("HTTP://Example.ORG/a/./b/../c/")]
    [InlineData("https://example.org")]
    [InlineData("https://example.org/?q=a%2fb&r=%C3%A9#frag")]
    [InlineData("urn:isbn:0451450523")]
    [InlineData("mailto:a@example.org")]
    [InlineData("http://[::1]:8080/x")]
    [InlineData("../a/b")]
    public void GivenValidUri_WhenToFhirUri_ThenEmittedByteForByte(string value)
    {
        var result = _converter.ToFhir(new DvUri { Value = value }, "uri", ConversionOptions.Default);

        result.ShouldBeLossless("uri", JsonValue.Create(value)!.ToJsonString());
        result.Value!.Value.GetValue<string>().ShouldBe(value);
    }

    [Theory]
    [InlineData("https://example.org/a b|c", "https://example.org/a%20b%7Cc")]
    [InlineData("https://example.org/café", "https://example.org/caf%C3%A9")]
    [InlineData("https://example.org/100%", "https://example.org/100%25")]
    [InlineData("https://example.org/a%2Fb c", "https://example.org/a%2Fb%20c")]
    public void GivenPlainTextUri_WhenToFhirUri_ThenPercentEncodedAndReported(string value, string expected)
    {
        var result = _converter.ToFhir(new DvUri { Value = value }, "uri", ConversionOptions.Default);

        result.ShouldBeLossy("uri", JsonValue.Create(expected)!.ToJsonString());
        result.ShouldHaveIssues(Warning("DV_URI.value[plain-text]", Mapping + "dv-uri.value.plain-text"));
    }

    [Fact]
    public void GivenPlainTextEhrUri_WhenToFhirUri_ThenPercentEncodedAndReported()
    {
        var result = _converter.ToFhir(new DvEhrUri { Value = "ehr://x/a b" }, "uri", ConversionOptions.Default);

        result.ShouldBeLossy("uri", "\"ehr://x/a%20b\"");
        result.ShouldHaveIssues(Warning("DV_EHR_URI.value[plain-text]", Mapping + "dv-uri.value.plain-text"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GivenMissingValue_WhenToFhirUri_ThenUnmapped(string? value)
    {
        var result = _converter.ToFhir(new DvUri { Value = value }, "uri", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_URI.value", Mapping + "dv-uri.value"));
    }

    [Fact]
    public void GivenMissingEhrUriValue_WhenToFhirUri_ThenUnmappedOnTheEhrRow()
    {
        var result = _converter.ToFhir(new DvEhrUri(), "uri", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_EHR_URI.value", Mapping + "dv-ehr-uri.value"));
    }

    [Fact]
    public void GivenAbsoluteUri_WhenToFhirUrl_ThenLossless()
    {
        var result = _converter.ToFhir(new DvUri { Value = "https://example.org/x" }, "url", ConversionOptions.Default);

        result.ShouldBeLossless("url", "\"https://example.org/x\"");
    }

    [Fact]
    public void GivenRelativeReference_WhenToFhirUrl_ThenUnmapped()
    {
        var result = _converter.ToFhir(new DvUri { Value = "../a/b" }, "url", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_URI.value", Mapping + "dv-uri.value"));
    }

    [Fact]
    public void GivenOidUri_WhenToFhirOid_ThenLossless()
    {
        var result = _converter.ToFhir(new DvUri { Value = "urn:oid:1.2.840.113556.1" }, "oid", ConversionOptions.Default);

        result.ShouldBeLossless("oid", "\"urn:oid:1.2.840.113556.1\"");
    }

    [Theory]
    [InlineData("https://example.org/x")]
    [InlineData("urn:oid:3.1")]
    [InlineData("urn:oid:1")]
    [InlineData("urn:oid:1.02")]
    public void GivenNonOidUri_WhenToFhirOid_ThenUnmapped(string value)
    {
        var result = _converter.ToFhir(new DvUri { Value = value }, "oid", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_URI.value[not-oid]", Mapping + "dv-uri.value.not-oid"));
    }

    [Fact]
    public void GivenUuidUri_WhenToFhirUuid_ThenLossless()
    {
        var result = _converter.ToFhir(new DvUri { Value = "urn:uuid:8f3c6b1e-1e5a-4a6b-9a3e-2b6f0c1d4e77" }, "uuid", ConversionOptions.Default);

        result.ShouldBeLossless("uuid", "\"urn:uuid:8f3c6b1e-1e5a-4a6b-9a3e-2b6f0c1d4e77\"");
    }

    [Theory]
    [InlineData("urn:uuid:8F3C6B1E-1E5A-4A6B-9A3E-2B6F0C1D4E77")]
    [InlineData("urn:uuid:not-a-uuid")]
    [InlineData("https://example.org/x")]
    public void GivenNonUuidUri_WhenToFhirUuid_ThenUnmapped(string value)
    {
        var result = _converter.ToFhir(new DvUri { Value = value }, "uuid", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_URI.value[not-uuid]", Mapping + "dv-uri.value.not-uuid"));
    }

    [Theory]
    [InlineData("http://example.org/Profile")]
    [InlineData("http://example.org/Profile|1.2.3")]
    public void GivenUrlWithOptionalVersion_WhenToFhirCanonical_ThenLossless(string value)
    {
        var result = _converter.ToFhir(new DvUri { Value = value }, "canonical", ConversionOptions.Default);

        result.ShouldBeLossless("canonical", JsonValue.Create(value)!.ToJsonString());
    }

    [Theory]
    [InlineData("http://example.org/Profile|")]
    [InlineData("http://example.org/Profile|1 2")]
    [InlineData("http://example.org/Profile|1|2")]
    [InlineData("Profile|1")]
    public void GivenMalformedCanonical_WhenToFhirCanonical_ThenUnmapped(string value)
    {
        var result = _converter.ToFhir(new DvUri { Value = value }, "canonical", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_URI.value", Mapping + "dv-uri.value"));
    }

    [Fact]
    public void GivenPlainTextCanonicalUrl_WhenToFhirCanonical_ThenOnlyTheUrlPartIsEncoded()
    {
        var result = _converter.ToFhir(new DvUri { Value = "http://example.org/a b|1.0" }, "canonical", ConversionOptions.Default);

        result.ShouldBeLossy("canonical", "\"http://example.org/a%20b|1.0\"");
        result.ShouldHaveIssues(Warning("DV_URI.value[plain-text]", Mapping + "dv-uri.value.plain-text"));
    }

    [Fact]
    public void GivenEhrUri_WhenToFhirUrl_ThenUnmapped()
    {
        var result = _converter.ToFhir(new DvEhrUri { Value = "ehr://x/1" }, "url", ConversionOptions.Default);

        result.ShouldBeUnmapped();
    }

    [Theory]
    [InlineData("uri")]
    [InlineData("url")]
    [InlineData("canonical")]
    public void GivenWebAddress_WhenToOpenEhrDvUri_ThenLosslessDvUri(string fhirType)
    {
        var source = FhirOf(fhirType, "\"https://example.org/guideline/anaemia\"");

        var result = _converter.ToOpenEhr(source, "DV_URI", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvUri>();
        dv.ShouldNotBeOfType<DvEhrUri>();
        dv.Value.ShouldBe("https://example.org/guideline/anaemia");
    }

    [Theory]
    [InlineData("oid", "urn:oid:1.2.3")]
    [InlineData("uuid", "urn:uuid:8f3c6b1e-1e5a-4a6b-9a3e-2b6f0c1d4e77")]
    [InlineData("canonical", "http://example.org/Profile|1.2.3")]
    [InlineData("uri", "HTTP://Example.ORG/a/./b/../c/")]
    public void GivenFhirUriFamilyValue_WhenToOpenEhrDvUri_ThenKeptExactly(string fhirType, string value)
    {
        var source = FhirOf(fhirType, JsonValue.Create(value)!.ToJsonString());

        var result = _converter.ToOpenEhr(source, "DV_URI", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvUri>().Value.ShouldBe(value);
    }

    [Fact]
    public void GivenEhrSchemeUri_WhenToOpenEhrDvUri_ThenDvEhrUri()
    {
        var source = FhirOf("uri", "\"ehr://8f3c6b1e-1e5a-4a6b-9a3e-2b6f0c1d4e77/compositions/1\"");

        var result = _converter.ToOpenEhr(source, "DV_URI", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvEhrUri>().Value.ShouldBe("ehr://8f3c6b1e-1e5a-4a6b-9a3e-2b6f0c1d4e77/compositions/1");
    }

    [Fact]
    public void GivenUppercaseEhrScheme_WhenToOpenEhrDvUri_ThenPlainDvUri()
    {
        var result = _converter.ToOpenEhr(FhirOf("uri", "\"EHR://x/1\""), "DV_URI", ConversionOptions.Default);

        result.Value.ShouldBeOfType<DvUri>().ShouldNotBeOfType<DvEhrUri>();
    }

    [Fact]
    public void GivenEhrSchemeUri_WhenToOpenEhrDvEhrUri_ThenLossless()
    {
        var result = _converter.ToOpenEhr(FhirOf("uri", "\"ehr://x/1\""), "DV_EHR_URI", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvEhrUri>().Value.ShouldBe("ehr://x/1");
    }

    [Fact]
    public void GivenOtherSchemeUri_WhenToOpenEhrDvEhrUri_ThenUnmapped()
    {
        var result = _converter.ToOpenEhr(FhirOf("uri", "\"https://example.org/x\""), "DV_EHR_URI", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("uri", Mapping + "dv-ehr-uri.value"));
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("42")]
    public void GivenEmptyOrNonStringUri_WhenToOpenEhr_ThenUnmapped(string json)
    {
        var result = _converter.ToOpenEhr(FhirOf("uri", json), "DV_URI", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("uri", Mapping + "dv-uri.value"));
    }

    [Fact]
    public void GivenPrimitiveElementOnUri_WhenToOpenEhr_ThenReportedAsNotCarried()
    {
        var source = new FhirValue(
            "uri",
            FhirVersion.R4,
            JsonValue.Create("https://example.org/x")!,
            new JsonObject { ["id"] = "u1" });

        var result = _converter.ToOpenEhr(source, "DV_URI", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("uri.id", null));
        result.Value.ShouldBeOfType<DvUri>().Value.ShouldBe("https://example.org/x");
    }
}
