// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>DV_IDENTIFIER against FHIR <c>Identifier</c> (IG mapping <c>dv-identifier-to-identifier</c>).</summary>
public class DataTypeConverterIdentifierTests
{
    private const string Mapping = "dv-identifier-to-identifier#";

    private readonly DataTypeConverter _converter = new();

    [Fact]
    public void GivenIssuerUriAndId_WhenToFhir_ThenSystemAndValue()
    {
        var dv = new DvIdentifier { Issuer = "http://example.org/lab", Id = "A-99" };

        var result = _converter.ToFhir(dv, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossless("Identifier", """{"system":"http://example.org/lab","value":"A-99"}""");
    }

    [Fact]
    public void GivenTypeAndAssignerInSystemValueForm_WhenToFhir_ThenCodingAndAssignerIdentifier()
    {
        var dv = new DvIdentifier
        {
            Id = "12345",
            Issuer = "http://example.org/hospital",
            Type = "http://terminology.hl7.org/CodeSystem/v2-0203::MR",
            Assigner = "http://example.org/org::OrgRef123",
        };

        var result = _converter.ToFhir(dv, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossless(
            "Identifier",
            """
            {"type":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/v2-0203","code":"MR"}]},
             "system":"http://example.org/hospital","value":"12345",
             "assigner":{"identifier":{"system":"http://example.org/org","value":"OrgRef123"}}}
            """);
    }

    [Fact]
    public void GivenIssuerThatIsNotAUri_WhenToFhir_ThenSystemIsEscapedUnderTheOpenEhrIdentifierNamespace()
    {
        var dv = new DvIdentifier { Issuer = "Lab 7", Id = "A-99" };

        var result = _converter.ToFhir(dv, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossless("Identifier", """{"system":"http://openehr.org/identifier/Lab%207","value":"A-99"}""");
    }

    [Fact]
    public void GivenFreeTextIssuerAndTheLiteralNamespaceUri_WhenToFhir_ThenTheCollidingLiteralIsReported()
    {
        var freeText = _converter.ToFhir(new DvIdentifier { Issuer = "Hospital", Id = "1" }, "Identifier", ConversionOptions.Default);
        var literal = _converter.ToFhir(new DvIdentifier { Issuer = "http://openehr.org/identifier/Hospital", Id = "1" }, "Identifier", ConversionOptions.Default);

        // Both issuers give the same system, so the inbound strip cannot tell them apart.
        freeText.ShouldBeLossless("Identifier", """{"system":"http://openehr.org/identifier/Hospital","value":"1"}""");
        literal.ShouldBeLossy("Identifier", """{"system":"http://openehr.org/identifier/Hospital","value":"1"}""");
        literal.ShouldHaveIssues(Warning("DV_IDENTIFIER.issuer", Mapping + "dv-identifier.issuer"));
    }

    [Fact]
    public void GivenUriMerelyContainingTheNamespaceText_WhenToFhir_ThenNoCollisionIsReported()
    {
        var dv = new DvIdentifier { Issuer = "http://example.org/http://openehr.org/identifier/Hospital", Id = "1" };

        var result = _converter.ToFhir(dv, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossless("Identifier", """{"system":"http://example.org/http://openehr.org/identifier/Hospital","value":"1"}""");
    }

    [Fact]
    public void GivenTypeAndAssignerWithoutSeparator_WhenToFhir_ThenPlaceholderSystemsCarryTheWholeString()
    {
        var dv = new DvIdentifier { Id = "1", Type = "MRN", Assigner = "Org" };

        var result = _converter.ToFhir(dv, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossless(
            "Identifier",
            """
            {"type":{"coding":[{"system":"http://openehr.org/identifier/type","code":"MRN"}]},
             "value":"1",
             "assigner":{"identifier":{"system":"http://openehr.org/identifier/assigner","value":"Org"}}}
            """);
    }

    [Fact]
    public void GivenTypeWithSeveralSeparators_WhenToFhir_ThenSplitsOnTheLastOne()
    {
        var dv = new DvIdentifier { Id = "1", Type = "urn:a::b::MR" };

        var result = _converter.ToFhir(dv, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossless("Identifier", """{"type":{"coding":[{"system":"urn:a::b","code":"MR"}]},"value":"1"}""");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GivenMissingId_WhenToFhir_ThenUnmapped(string? id)
    {
        var result = _converter.ToFhir(new DvIdentifier { Id = id, Issuer = "urn:x" }, "Identifier", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_IDENTIFIER.id", Mapping + "dv-identifier.id"));
    }

    [Fact]
    public void GivenMedicalRecordNumberIdentifier_WhenToOpenEhr_ThenFieldsMapAndUseAndPeriodAreReported()
    {
        var source = FhirOf(
            "Identifier",
            """
            {"use":"usual",
             "type":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/v2-0203","code":"MR"}]},
             "system":"http://example.org/hospital","value":"12345","period":{"start":"2020-01-01"},
             "assigner":{"identifier":{"system":"http://example.org/org","value":"OrgRef123"}}}
            """);

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(
            Warning("Identifier.use", Mapping + "fhir:identifier.use"),
            Warning("Identifier.period", Mapping + "fhir:identifier.period"));
        var dv = result.Value.ShouldBeOfType<DvIdentifier>();
        dv.Id.ShouldBe("12345");
        dv.Issuer.ShouldBe("http://example.org/hospital");
        dv.Type.ShouldBe("http://terminology.hl7.org/CodeSystem/v2-0203::MR");
        dv.Assigner.ShouldBe("http://example.org/org::OrgRef123");
    }

    [Fact]
    public void GivenPlainIdentifier_WhenToOpenEhr_ThenLossless()
    {
        var source = FhirOf("Identifier", """{"system":"http://example.org/lab","value":"A-99"}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvIdentifier>();
        dv.Id.ShouldBe("A-99");
        dv.Issuer.ShouldBe("http://example.org/lab");
        dv.Type.ShouldBeNull();
        dv.Assigner.ShouldBeNull();
    }

    [Fact]
    public void GivenSystemUnderTheOpenEhrIdentifierNamespace_WhenToOpenEhr_ThenIssuerIsTheUnescapedRemainder()
    {
        var source = FhirOf("Identifier", """{"system":"http://openehr.org/identifier/Lab%207","value":"A-99"}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvIdentifier>().Issuer.ShouldBe("Lab 7");
    }

    [Fact]
    public void GivenPlaceholderTypeAndAssignerSystems_WhenToOpenEhr_ThenBareCodeAndValue()
    {
        var source = FhirOf(
            "Identifier",
            """
            {"type":{"coding":[{"system":"http://openehr.org/identifier/type","code":"MRN"}]},"value":"1",
             "assigner":{"identifier":{"system":"http://openehr.org/identifier/assigner","value":"Org"}}}
            """);

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvIdentifier>();
        dv.Type.ShouldBe("MRN");
        dv.Assigner.ShouldBe("Org");
    }

    [Fact]
    public void GivenIdentifierWithoutValue_WhenToOpenEhr_ThenUnmapped()
    {
        var source = FhirOf("Identifier", """{"system":"http://example.org/lab"}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Identifier.value[absent]", Mapping + "dv-identifier.id"));
    }

    [Fact]
    public void GivenSeveralTypeCodings_WhenToOpenEhr_ThenUserSelectedCodingWinsAndTheRestIsReported()
    {
        var source = FhirOf(
            "Identifier",
            """
            {"type":{"coding":[{"system":"urn:a","code":"x"},{"system":"urn:b","code":"y","userSelected":true}],"text":"Y"},
             "value":"1"}
            """);

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Identifier.type", Mapping + "dv-identifier.type"));
        result.Value.ShouldBeOfType<DvIdentifier>().Type.ShouldBe("urn:b::y");
    }

    [Fact]
    public void GivenTypeCodingWithoutCode_WhenToOpenEhr_ThenTypeIsNotCarriedAndReported()
    {
        var source = FhirOf("Identifier", """{"type":{"text":"Medical record"},"value":"1"}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Identifier.type", Mapping + "dv-identifier.type"));
        result.Value.ShouldBeOfType<DvIdentifier>().Type.ShouldBeNull();
    }

    [Fact]
    public void GivenAssignerReferenceOnly_WhenToOpenEhr_ThenAssignerIsNotCarriedAndReported()
    {
        var source = FhirOf("Identifier", """{"value":"1","assigner":{"reference":"Organization/1","display":"Org"}}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Identifier.assigner", Mapping + "dv-identifier.assigner"));
        result.Value.ShouldBeOfType<DvIdentifier>().Assigner.ShouldBeNull();
    }

    [Fact]
    public void GivenAssignerWithIdentifierAndDisplay_WhenToOpenEhr_ThenIdentifierIsCarriedAndDisplayReported()
    {
        var source = FhirOf(
            "Identifier",
            """{"value":"1","assigner":{"display":"Org","identifier":{"system":"urn:org","value":"O1"}}}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Identifier.assigner", Mapping + "dv-identifier.assigner"));
        result.Value.ShouldBeOfType<DvIdentifier>().Assigner.ShouldBe("urn:org::O1");
    }

    [Fact]
    public void GivenIdentifierWithExtension_WhenToOpenEhr_ThenReportedWithoutLedgerRow()
    {
        var source = FhirOf("Identifier", """{"value":"1","extension":[{"url":"urn:x","valueString":"y"}]}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Identifier.extension", null));
    }

    [Fact]
    public void GivenSystemThatIsNotAString_WhenToOpenEhr_ThenUnmappedAndTheIssuerRowIsCited()
    {
        var source = FhirOf("Identifier", """{"system":5,"value":"1"}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Identifier.system", Mapping + "dv-identifier.issuer"));
    }

    [Fact]
    public void GivenEmptySystem_WhenToOpenEhr_ThenIssuerIsNotCarriedAndReported()
    {
        var source = FhirOf("Identifier", """{"system":"","value":"1"}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Identifier.system", Mapping + "dv-identifier.issuer"));
        result.Value.ShouldBeOfType<DvIdentifier>().Issuer.ShouldBeNull();
    }

    [Theory]
    [InlineData("urn:a", "x::y")]
    [InlineData("http://openehr.org/identifier/type", "x::y")]
    [InlineData(null, "x::y")]
    public void GivenTypeCodeContainingTheSeparator_WhenToOpenEhr_ThenCarriedAndReportedAsNotRoundTripping(string? system, string code)
    {
        var coding = system is null ? $$"""{"code":"{{code}}"}""" : $$"""{"system":"{{system}}","code":"{{code}}"}""";
        var source = FhirOf("Identifier", $$"""{"type":{"coding":[{{coding}}]},"value":"1"}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Identifier.type.coding.code", Mapping + "dv-identifier.type"));
        result.Value.ShouldBeOfType<DvIdentifier>().Type.ShouldNotBeNull();
    }

    [Fact]
    public void GivenAssignerValueContainingTheSeparator_WhenToOpenEhr_ThenCarriedAndReportedAsNotRoundTripping()
    {
        var source = FhirOf("Identifier", """{"value":"1","assigner":{"identifier":{"system":"urn:org","value":"O::1"}}}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Identifier.assigner.identifier.value", Mapping + "dv-identifier.assigner"));
        result.Value.ShouldBeOfType<DvIdentifier>().Assigner.ShouldBe("urn:org::O::1");
    }

    [Fact]
    public void GivenSystemContainingTheSeparator_WhenToOpenEhr_ThenItRoundTripsAndIsNotReported()
    {
        var source = FhirOf("Identifier", """{"type":{"coding":[{"system":"urn:a::b","code":"MR"}]},"value":"1"}""");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvIdentifier>().Type.ShouldBe("urn:a::b::MR");
    }

    [Fact]
    public void GivenIdentifierThatIsNotAnObject_WhenToOpenEhr_ThenUnmapped()
    {
        var source = FhirOf("Identifier", "\"12345\"");

        var result = _converter.ToOpenEhr(source, "DV_IDENTIFIER", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldHaveSingleItem().Path.ShouldBe("Identifier");
    }

    [Fact]
    public void GivenIdentifierRoundTrip_WhenConverted_ThenTheDvIdentifierIsReproduced()
    {
        var dv = new DvIdentifier { Id = "9", Issuer = "Lab 7", Type = "urn:a::MR", Assigner = "Org" };

        var fhir = _converter.ToFhir(dv, "Identifier", ConversionOptions.Default).Value.ShouldNotBeNull();
        var back = _converter.ToOpenEhr(fhir, "DV_IDENTIFIER", ConversionOptions.Default).Value.ShouldBeOfType<DvIdentifier>();

        back.Id.ShouldBe("9");
        back.Issuer.ShouldBe("Lab 7");
        back.Type.ShouldBe("urn:a::MR");
        back.Assigner.ShouldBe("Org");
    }
}
