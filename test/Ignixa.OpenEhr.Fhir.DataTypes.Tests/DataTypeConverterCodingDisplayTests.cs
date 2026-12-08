// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// <see cref="ConversionOptions.CodingDisplay"/>: whether the defining coding's display may fall back to
/// DV_CODED_TEXT.value when defining_code has no preferred_term (the KDS Laborbericht specimen type has only
/// its value). The preferred term always wins, and mapping codings are never affected.
/// </summary>
public class DataTypeConverterCodingDisplayTests
{
    private const string Snomed = "http://snomed.info/sct";
    private const string Icd10 = "http://hl7.org/fhir/sid/icd-10";
    private const string VenousBlood = "Venous blood specimen (specimen)";
    private const string ValueRow = "dv-coded-text-to-codeable-concept#dv-coded-text.value";
    private const string MappingsRow = "dv-coded-text-to-codeable-concept#dv-coded-text.mappings";
    private const string WithMappingsRow = "dv-coded-text-to-codeable-concept#dv-coded-text.defining_code.with-mappings";

    private static readonly ConversionOptions Fallback = ConversionOptions.Default with { CodingDisplay = CodingDisplayPolicy.FallbackToValue };

    private readonly DataTypeConverter _converter = new();

    // ── CodeableConcept: the defining coding ─────────────────────────────────

    [Fact]
    public void GivenKdsSpecimenTypeWithoutPreferredTerm_WhenToFhirCodeableConceptWithFallback_ThenValueIsTheDefiningDisplayLosslessly()
    {
        var result = _converter.ToFhir(Specimen(VenousBlood, preferredTerm: null), "CodeableConcept", Fallback);

        result.ShouldBeLossless(
            "CodeableConcept",
            $$"""{"coding":[{"system":"{{Snomed}}","code":"122555007","display":"{{VenousBlood}}"}],"text":"{{VenousBlood}}"}""");
    }

    [Fact]
    public void GivenKdsSpecimenTypeWithoutPreferredTerm_WhenToFhirCodeableConceptByDefault_ThenDefiningCodingHasNoDisplay()
    {
        var result = _converter.ToFhir(Specimen(VenousBlood, preferredTerm: null), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossless("CodeableConcept", $$"""{"coding":[{"system":"{{Snomed}}","code":"122555007"}],"text":"{{VenousBlood}}"}""");
    }

    [Fact]
    public void GivenEmptyPreferredTerm_WhenToFhirCodeableConceptWithFallback_ThenItCountsAsMissing()
    {
        var result = _converter.ToFhir(Specimen(VenousBlood, preferredTerm: string.Empty), "CodeableConcept", Fallback);

        result.ShouldBeLossless(
            "CodeableConcept",
            $$"""{"coding":[{"system":"{{Snomed}}","code":"122555007","display":"{{VenousBlood}}"}],"text":"{{VenousBlood}}"}""");
    }

    [Fact]
    public void GivenPreferredTermAndDifferentValue_WhenToFhirCodeableConceptWithFallback_ThenPreferredTermWins()
    {
        var result = _converter.ToFhir(Specimen("Venous blood", VenousBlood), "CodeableConcept", Fallback);

        result.ShouldBeLossless(
            "CodeableConcept",
            $$"""{"coding":[{"system":"{{Snomed}}","code":"122555007","display":"{{VenousBlood}}"}],"text":"Venous blood"}""");
    }

    [Fact]
    public void GivenNoValueAndNoPreferredTerm_WhenToFhirCodeableConceptWithFallback_ThenNoDisplayIsInvented()
    {
        var source = new DvCodedText { DefiningCode = Phrase(Snomed, "122555007") };

        var result = _converter.ToFhir(source, "CodeableConcept", Fallback);

        result.ShouldBeLossless("CodeableConcept", $$"""{"coding":[{"system":"{{Snomed}}","code":"122555007"}]}""");
    }

    [Fact]
    public void GivenMappingWithoutPreferredTerm_WhenToFhirCodeableConceptWithFallback_ThenOnlyTheDefiningCodingFallsBack()
    {
        var source = Specimen(VenousBlood, preferredTerm: null);
        source.Mappings = [new TermMapping { Match = '=', Target = Phrase(Icd10, "D64.9") }];

        var result = _converter.ToFhir(source, "CodeableConcept", Fallback);

        result.ShouldBeLossy(
            "CodeableConcept",
            $$"""{"coding":[{"system":"{{Snomed}}","code":"122555007","display":"{{VenousBlood}}"},{"system":"{{Icd10}}","code":"D64.9"}],"text":"{{VenousBlood}}"}""");
        result.ShouldHaveIssues(Warning("DV_CODED_TEXT.mappings.match", MappingsRow), Warning("DV_CODED_TEXT.defining_code[with-mappings]", WithMappingsRow));
    }

    // ── bare Coding: the value fallback predates the option and is kept under both settings ──

    [Theory]
    [InlineData(CodingDisplayPolicy.PreferredTermOnly)]
    [InlineData(CodingDisplayPolicy.FallbackToValue)]
    public void GivenKdsSpecimenTypeWithoutPreferredTerm_WhenToFhirCoding_ThenValueIsTheDisplayUnderEitherPolicy(CodingDisplayPolicy policy)
    {
        var options = ConversionOptions.Default with { CodingDisplay = policy };

        var result = _converter.ToFhir(Specimen(VenousBlood, preferredTerm: null), "Coding", options);

        result.ShouldBeLossless("Coding", $$"""{"system":"{{Snomed}}","code":"122555007","display":"{{VenousBlood}}"}""");
    }

    [Fact]
    public void GivenPreferredTermAndDifferentValue_WhenToFhirCodingWithFallback_ThenPreferredTermWinsAndTheLostValueIsReported()
    {
        var result = _converter.ToFhir(Specimen("Venous blood", VenousBlood), "Coding", Fallback);

        result.ShouldBeLossy("Coding", $$"""{"system":"{{Snomed}}","code":"122555007","display":"{{VenousBlood}}"}""");
        result.ShouldHaveIssues(Warning("DV_CODED_TEXT.value", ValueRow));
    }

    private static DvCodedText Specimen(string value, string? preferredTerm) =>
        new() { Value = value, DefiningCode = Phrase(Snomed, "122555007", preferredTerm) };

    private static CodePhrase Phrase(string terminologyId, string code, string? preferredTerm = null) =>
        new() { TerminologyId = new TerminologyId { Value = terminologyId }, CodeString = code, PreferredTerm = preferredTerm };
}
