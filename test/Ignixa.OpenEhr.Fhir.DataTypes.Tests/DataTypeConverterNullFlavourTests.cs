// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// ELEMENT.null_flavour against data-absent-reason (IG mapping <c>null-flavour-to-data-absent-reason</c>), as
/// the native Observation-style <c>CodeableConcept</c> and as the generic <c>data-absent-reason</c> extension.
/// The direct pairs (253, 272, 273) are lossless; the ISO 21090 nullFlavor gap is reported only when an inbound
/// instance carries that extension.
/// </summary>
public class DataTypeConverterNullFlavourTests
{
    private const string Dar = "http://terminology.hl7.org/CodeSystem/data-absent-reason";
    private const string DarExtension = "http://hl7.org/fhir/StructureDefinition/data-absent-reason";
    private const string IsoExtension = "http://hl7.org/fhir/StructureDefinition/iso21090-nullFlavor";

    private const string Row = "null-flavour-to-data-absent-reason#";
    private const string IsoRow = Row + "fhir:iso21090-nullflavor";
    private const string CodeRow = Row + "null-flavour.code_string";

    private static readonly (string, ConversionIssueSeverity, string?) InboundIso = Warning("Element.extension[iso21090-nullFlavor]", IsoRow);

    private readonly DataTypeConverter _converter = new();

    // ── to FHIR ──────────────────────────────────────────────────────────────

    [Fact]
    public void GivenMaskedFixture01_WhenToFhirCodeableConcept_ThenLosslessMasked()
    {
        var result = _converter.ToFhir(Flavour("masked", "272"), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossless("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"masked"}],"text":"masked"}""");
    }

    [Fact]
    public void GivenNoInformationFixture02_WhenToFhirCodeableConcept_ThenUnknownWithTheConflationReported()
    {
        var result = _converter.ToFhir(Flavour("no information", "271"), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossy("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"unknown"}],"text":"no information"}""");
        result.ShouldHaveIssues(Warning("NULL_FLAVOUR.defining_code.code_string", CodeRow));
    }

    [Theory]
    [InlineData("253", "unknown")]
    [InlineData("272", "masked")]
    [InlineData("273", "not-applicable")]
    public void GivenDirectNullFlavour_WhenToFhirCodeableConcept_ThenLossless(string code, string dar)
    {
        var result = _converter.ToFhir(Flavour(dar, code), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossless("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"{{dar}}"}],"text":"{{dar}}"}""");
    }

    [Fact]
    public void GivenNullFlavourWithoutValue_WhenToFhirCodeableConcept_ThenTextIsOmitted()
    {
        var result = _converter.ToFhir(Flavour(null, "253"), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossless("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"unknown"}]}""");
    }

    [Theory]
    [InlineData("272", "masked", "masked")]
    [InlineData("253", null, "unknown")]
    [InlineData("273", "not applicable", "not-applicable")]
    public void GivenValueMatchingTheCode_WhenToFhirExtension_ThenLosslessDataAbsentReasonExtension(string code, string? value, string dar)
    {
        var result = _converter.ToFhir(Flavour(value, code), "Extension", ConversionOptions.Default);

        result.ShouldBeLossless("Extension", $$"""{"url":"{{DarExtension}}","valueCode":"{{dar}}"}""");
    }

    [Fact]
    public void GivenValueTheExtensionCannotHold_WhenToFhirExtension_ThenValueIsReported()
    {
        var result = _converter.ToFhir(Flavour("no information", "271"), "Extension", ConversionOptions.Default);

        result.ShouldBeLossy("Extension", $$"""{"url":"{{DarExtension}}","valueCode":"unknown"}""");
        result.ShouldHaveIssues(Warning("NULL_FLAVOUR.defining_code.code_string", CodeRow), Warning("NULL_FLAVOUR.value", Row + "null-flavour.value"));
    }

    [Fact]
    public void GivenCustomValueOnADirectCode_WhenToFhirExtension_ThenOnlyTheValueIsReported()
    {
        var result = _converter.ToFhir(Flavour("withheld by patient", "272"), "Extension", ConversionOptions.Default);

        result.ShouldBeLossy("Extension", $$"""{"url":"{{DarExtension}}","valueCode":"masked"}""");
        result.ShouldHaveIssues(Warning("NULL_FLAVOUR.value", Row + "null-flavour.value"));
    }

    [Fact]
    public void GivenCodeOutsideTheNullFlavourSet_WhenToFhir_ThenUnmappedRatherThanGuessingUnknown()
    {
        var result = _converter.ToFhir(Flavour("other", "999"), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("NULL_FLAVOUR.defining_code.code_string", CodeRow));
    }

    [Fact]
    public void GivenNonOpenEhrTerminology_WhenToFhir_ThenUnmapped()
    {
        var source = new NullFlavour(new DvCodedText
        {
            Value = "masked",
            DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "local" }, CodeString = "272" },
        });

        var result = _converter.ToFhir(source, "Extension", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("NULL_FLAVOUR.defining_code.terminology_id", Row + "null-flavour.terminology_id"));
    }

    [Fact]
    public void GivenNullFlavourWithoutDefiningCode_WhenToFhir_ThenUnmappedWithoutThrowing()
    {
        var result = _converter.ToFhir(new NullFlavour(new DvCodedText { Value = "masked" }), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("NULL_FLAVOUR.defining_code", CodeRow));
    }

    [Fact]
    public void GivenNullFlavourWrappingNothing_WhenConstructing_ThenThrows()
    {
        Should.Throw<ArgumentNullException>(() => new NullFlavour(null!));
    }

    [Fact]
    public void GivenR5Options_WhenToFhir_ThenValueIsStampedR5()
    {
        var options = ConversionOptions.Default with { FhirVersion = FhirVersion.R5 };

        var result = _converter.ToFhir(Flavour("masked", "272"), "Extension", options);

        result.Value.ShouldNotBeNull().FhirVersion.ShouldBe(FhirVersion.R5);
    }

    // ── to openEHR: CodeableConcept ──────────────────────────────────────────

    [Fact]
    public void GivenMaskedFixture01_WhenToOpenEhrNullFlavour_ThenLosslessOpenEhr272()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"masked"}],"text":"masked"}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        ShouldBeFlavour(result.Value, "masked", "272");
    }

    [Fact]
    public void GivenAskedUnknownFixture03_WhenToOpenEhrNullFlavour_ThenCollapsesOnto253()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"asked-unknown"}],"text":"asked but unknown"}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("CodeableConcept.coding.code", CodeRow));
        ShouldBeFlavour(result.Value, "asked but unknown", "253");
    }

    [Theory]
    [InlineData("unknown", "253", false)]
    [InlineData("masked", "272", false)]
    [InlineData("not-applicable", "273", false)]
    [InlineData("asked-unknown", "253", true)]
    [InlineData("temp-unknown", "253", true)]
    [InlineData("not-asked", "253", true)]
    [InlineData("asked-declined", "272", true)]
    [InlineData("unsupported", "273", true)]
    [InlineData("as-text", "271", true)]
    [InlineData("error", "271", true)]
    [InlineData("not-a-number", "253", true)]
    [InlineData("negative-infinity", "253", true)]
    [InlineData("positive-infinity", "253", true)]
    [InlineData("not-performed", "253", true)]
    [InlineData("not-permitted", "272", true)]
    [InlineData("no-such-code", "253", true)]
    public void GivenDataAbsentReasonCode_WhenToOpenEhrNullFlavour_ThenNullFlavourTableWithTheFixedRubric(string dar, string expected, bool conflated)
    {
        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"{{dar}}"}]}"""), "NULL_FLAVOUR", ConversionOptions.Default);

        if (conflated)
        {
            result.Fidelity.ShouldBe(Fidelity.Lossy);
            result.ShouldHaveIssues(Warning("CodeableConcept.coding.code", CodeRow));
        }
        else
        {
            result.Fidelity.ShouldBe(Fidelity.Lossless);
            result.Issues.ShouldBeEmpty();
        }

        ShouldBeFlavour(result.Value, RubricOf(expected), expected);
    }

    [Fact]
    public void GivenIso21090NullFlavorExtension_WhenToOpenEhrNullFlavour_ThenTheUnreadExtensionIsReported()
    {
        var source = FhirOf("CodeableConcept", $$"""{"extension":[{"url":"{{IsoExtension}}","valueCode":"MSK"}],"coding":[{"system":"{{Dar}}","code":"masked"}]}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(InboundIso);
        ShouldBeFlavour(result.Value, "masked", "272");
    }

    [Fact]
    public void GivenIso21090NullFlavorExtensionOnTheCoding_WhenToOpenEhrNullFlavour_ThenReportedOnce()
    {
        var source = FhirOf("CodeableConcept", $$"""{"extension":[{"url":"{{IsoExtension}}","valueCode":"MSK"}],"coding":[{"system":"{{Dar}}","code":"masked","extension":[{"url":"{{IsoExtension}}","valueCode":"MSK"}]}]}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldHaveIssues(InboundIso);
    }

    [Fact]
    public void GivenUnknownExtensionOnTheCodeableConcept_WhenToOpenEhrNullFlavour_ThenReportedAsDropped()
    {
        var source = FhirOf("CodeableConcept", $$"""{"extension":[{"url":"http://example.org/x","valueString":"y"}],"coding":[{"system":"{{Dar}}","code":"masked"}]}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("CodeableConcept.extension[http://example.org/x]", null));
    }

    [Theory]
    [InlineData(NullFlavourCode.Unknown, "253")]
    [InlineData(NullFlavourCode.NoInformation, "271")]
    [InlineData(NullFlavourCode.Masked, "272")]
    [InlineData(NullFlavourCode.NotApplicable, "273")]
    public void GivenAskedDeclinedPolicy_WhenToOpenEhrAskedDeclined_ThenPolicyCodeIsUsed(NullFlavourCode policy, string expected)
    {
        var options = ConversionOptions.Default with { AskedDeclinedNullFlavour = policy };

        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"asked-declined"}]}"""), "NULL_FLAVOUR", options);

        ShouldBeFlavour(result.Value, RubricOf(expected), expected);
    }

    [Theory]
    [InlineData(NullFlavourCode.Unknown, "253")]
    [InlineData(NullFlavourCode.NotApplicable, "273")]
    public void GivenNotPermittedPolicy_WhenToOpenEhrNotPermitted_ThenPolicyCodeIsUsed(NullFlavourCode policy, string expected)
    {
        var options = ConversionOptions.Default with { NotPermittedNullFlavour = policy };

        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"not-permitted"}]}"""), "NULL_FLAVOUR", options);

        ShouldBeFlavour(result.Value, RubricOf(expected), expected);
    }

    [Fact]
    public void GivenDisplayButNoText_WhenToOpenEhrNullFlavour_ThenTheFixedRubricNotTheDisplayIsTheValue()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"masked","display":"Masked"}]}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        ShouldBeFlavour(result.Value, "masked", "272");
    }

    [Fact]
    public void GivenDistinctDisplayButNoText_WhenToOpenEhrNullFlavour_ThenDroppedDisplayIsReportedAndRubricUnchanged()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"masked","display":"Withheld at the patient's request"}]}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("CodeableConcept.coding.display", Row + "null-flavour.value"));
        ShouldBeFlavour(result.Value, "masked", "272");
    }

    [Fact]
    public void GivenDistinctDisplayAndText_WhenToOpenEhrNullFlavour_ThenDroppedDisplayIsReportedAndTextStaysTheValue()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"masked","display":"Withheld at the patient's request"}],"text":"masked by consent"}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("CodeableConcept.coding.display", Row + "null-flavour.value"));
        ShouldBeFlavour(result.Value, "masked by consent", "272");
    }

    [Theory]
    [InlineData("masked", "Masked", null)]
    [InlineData("masked", "masked", null)]
    [InlineData("not-applicable", "Not Applicable", null)]
    [InlineData("asked-declined", "Asked & Declined", null)]
    [InlineData("not-a-number", "Not a Number", null)]
    [InlineData("error", "Error", "instrument fault")]
    [InlineData("masked", "Masked by consent", "masked by consent")]
    public void GivenOrdinaryDisplay_WhenToOpenEhrNullFlavour_ThenNoDisplayIssue(string dar, string display, string? text)
    {
        var textMember = text is null ? string.Empty : ",\"text\":\"" + text + "\"";
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"{{dar}}","display":"{{display}}"}]{{textMember}} }""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.Issues.ShouldNotContain(i => i.Path == "CodeableConcept.coding.display");
    }

    [Fact]
    public void GivenTextOnAConflatedCode_WhenToOpenEhrNullFlavour_ThenTextIsTheValue()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Dar}}","code":"error","display":"Error"}],"text":"instrument fault"}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        ShouldBeFlavour(result.Value, "instrument fault", "271");
    }

    [Fact]
    public void GivenOtherCodingsBesideTheDataAbsentReason_WhenToOpenEhrNullFlavour_ThenDarCodingIsUsedAndOthersReported()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"http://example.org","code":"x"},{"system":"{{Dar}}","code":"not-applicable"}]}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("CodeableConcept.coding", null));
        ShouldBeFlavour(result.Value, "not applicable", "273");
    }

    [Fact]
    public void GivenNoDataAbsentReasonCoding_WhenToOpenEhrNullFlavour_ThenUnmapped()
    {
        var source = FhirOf("CodeableConcept", """{"coding":[{"system":"http://example.org","code":"masked"}]}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("CodeableConcept.coding.system", Row + "null-flavour.terminology_id"));
    }

    [Theory]
    [InlineData("""{"text":"masked"}""")]
    [InlineData("""{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/data-absent-reason"}]}""")]
    public void GivenNoDataAbsentReasonCode_WhenToOpenEhrNullFlavour_ThenUnmapped(string json)
    {
        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", json), "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("CodeableConcept.coding[absent]", CodeRow));
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{"coding":"masked"}""")]
    [InlineData("""{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/data-absent-reason","code":5}]}""")]
    public void GivenMalformedCodeableConcept_WhenToOpenEhrNullFlavour_ThenUnmappedWithoutThrowing(string json)
    {
        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", json), "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Severity == ConversionIssueSeverity.Fatal);
    }

    // ── to openEHR: Extension ────────────────────────────────────────────────

    [Fact]
    public void GivenDataAbsentReasonExtension_WhenToOpenEhrNullFlavour_ThenLosslessWithTheFixedRubric()
    {
        var source = FhirOf("Extension", $$"""{"url":"{{DarExtension}}","valueCode":"masked"}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        ShouldBeFlavour(result.Value, "masked", "272");
    }

    [Fact]
    public void GivenNotApplicableExtension_WhenToOpenEhrNullFlavour_ThenRubricIsTheOpenEhrWording()
    {
        var source = FhirOf("Extension", $$"""{"url":"{{DarExtension}}","valueCode":"not-applicable"}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        ShouldBeFlavour(result.Value, "not applicable", "273");
    }

    [Fact]
    public void GivenConflatingExtensionCode_WhenToOpenEhrNullFlavour_ThenCodeIsReportedAtTheExtension()
    {
        var source = FhirOf("Extension", $$"""{"url":"{{DarExtension}}","valueCode":"error"}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Element.extension[data-absent-reason].valueCode", CodeRow));
        ShouldBeFlavour(result.Value, "no information", "271");
    }

    [Fact]
    public void GivenOtherExtension_WhenToOpenEhrNullFlavour_ThenUnmapped()
    {
        var source = FhirOf("Extension", """{"url":"http://example.org/other","valueCode":"masked"}""");

        var result = _converter.ToOpenEhr(source, "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Element.extension[data-absent-reason]", Row + "null-flavour.observation-data-absent-reason"));
    }

    [Theory]
    [InlineData("""{"url":"http://hl7.org/fhir/StructureDefinition/data-absent-reason"}""")]
    [InlineData("""{"url":"http://hl7.org/fhir/StructureDefinition/data-absent-reason","valueCode":1}""")]
    public void GivenExtensionWithoutValueCode_WhenToOpenEhrNullFlavour_ThenUnmapped(string json)
    {
        var result = _converter.ToOpenEhr(FhirOf("Extension", json), "NULL_FLAVOUR", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Element.extension[data-absent-reason].valueCode", CodeRow));
    }

    [Fact]
    public void GivenPlainCodedText_WhenToFhirCodeableConcept_ThenGenericCodedMappingNotNullFlavour()
    {
        var plain = Flavour("masked", "272").Value;

        var result = _converter.ToFhir(plain, "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossless("CodeableConcept", """{"coding":[{"system":"openehr","code":"272"}],"text":"masked"}""");
    }

    [Theory]
    [InlineData((NullFlavourCode)0)]
    [InlineData((NullFlavourCode)99)]
    public void GivenUndefinedNullFlavourPolicy_WhenSettingOptions_ThenThrowsArgumentOutOfRange(NullFlavourCode code)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ConversionOptions.Default with { AskedDeclinedNullFlavour = code });
        Should.Throw<ArgumentOutOfRangeException>(() => ConversionOptions.Default with { NotPermittedNullFlavour = code });
    }

    [Fact]
    public void GivenDefaultOptions_WhenReadingNullFlavourPolicies_ThenBothDefaultToMasked()
    {
        ConversionOptions.Default.AskedDeclinedNullFlavour.ShouldBe(NullFlavourCode.Masked);
        ConversionOptions.Default.NotPermittedNullFlavour.ShouldBe(NullFlavourCode.Masked);
    }

    private static string RubricOf(string code) => code switch
    {
        "253" => "unknown",
        "271" => "no information",
        "272" => "masked",
        _ => "not applicable",
    };

    private static NullFlavour Flavour(string? value, string code) =>
        new(new DvCodedText
        {
            Value = value,
            DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = code },
        });

    private static void ShouldBeFlavour(object? value, string expectedValue, string expectedCode)
    {
        var dv = value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe(expectedValue);
        var code = dv.DefiningCode.ShouldNotBeNull();
        code.TerminologyId.ShouldNotBeNull().Value.ShouldBe("openehr");
        code.CodeString.ShouldBe(expectedCode);
        dv.Mappings.ShouldBeNull();
    }
}
