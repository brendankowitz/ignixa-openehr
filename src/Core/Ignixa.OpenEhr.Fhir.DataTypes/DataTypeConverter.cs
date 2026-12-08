// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// The IG data-type converter: one <c>switch</c> per direction dispatches each (source, target) pair to a
/// mapping family implemented in a <c>DataTypeConverter.{Family}.cs</c> part.
/// </summary>
/// <remarks>Stateless and safe for concurrent use; the policy arrives per call in <see cref="ConversionOptions"/>.</remarks>
public sealed partial class DataTypeConverter : IDataTypeConverter
{
    public ConversionResult<FhirValue> ToFhir(object dv, string targetFhirType, ConversionOptions options)
    {
        ArgumentNullException.ThrowIfNull(dv);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFhirType);
        ArgumentNullException.ThrowIfNull(options);

        // A derived RM type must be matched before its base (DV_CODED_TEXT before DV_TEXT).
        return (dv, targetFhirType) switch
        {
            (DvBoolean source, FhirBoolean) => BooleanToFhir(source, options),
            (CodePhrase source, FhirCoding) => CodePhraseToFhir(source, options),
            (DvCodedText source, FhirCodeableConcept) => CodedTextToCodeableConcept(source, options),
            (DvCodedText source, FhirCoding) => CodedTextToCoding(source, options),
            (CodePhrase source, FhirCode) => CodePhraseToCode(source, options),
            (DvCodedText source, FhirCode) => CodedTextToCode(source, options),
            (DvCodedText source, FhirIdentifier) => CodedTextToIdentifier(source, options),
            (TermMapping source, FhirCoding) => TermMappingToFhir(source, options),
            (NullFlavour source, FhirCodeableConcept or FhirExtension) => NullFlavourToFhir(source, targetFhirType, options),
            (DvText source, FhirString or FhirMarkdown) when source is not DvCodedText => TextToFhir(source, targetFhirType, options),
            (DvText source, FhirIdentifier) when source is not DvCodedText => TextToIdentifier(source, options),
            (DvQuantity source, FhirQuantity) => QuantityToFhir(source, FullQuantity, options),
            (DvQuantity source, FhirSimpleQuantity) => QuantityToFhir(source, SimpleQuantity, options),
            (DvQuantity source, FhirMoney) => MoneyToFhir(source, options),
            (DvCount source, FhirCount) => CountToFhir(source, options),
            (int source, FhirInteger or FhirUnsignedInt or FhirPositiveInt) => IntegerToFhir(source, targetFhirType, options),
            (DvProportion source, FhirRatio) => ProportionToFhir(source, options),
            (_, FhirRange or FhirPeriod) when AsInterval(dv) is { } interval => IntervalToFhir(interval, targetFhirType, options),
            (DvDate source, FhirDate or FhirDateTime) => DateToFhir(source, targetFhirType, options),
            (DvTime source, FhirTime) => TimeToFhir(source, options),
            (DvDateTime source, FhirDateTime or FhirInstant) => DateTimeToFhir(source, targetFhirType, options),
            (DvDuration source, FhirDuration) => DurationToFhir(source, options),
            (DvIdentifier source, FhirIdentifier) => IdentifierToFhir(source, options),
            (DvEhrUri source, FhirUri) => UriToFhir(source, targetFhirType, options),
            (DvUri source, FhirUri or FhirUrl or FhirCanonical or FhirOid or FhirUuid) when source is not DvEhrUri => UriToFhir(source, targetFhirType, options),
            (DvMultimedia source, FhirAttachment) => MultimediaToFhir(source, options),
            (DvParsable source, FhirString) => ParsableToFhir(source, options),
            _ => Fatal<FhirValue>(SourceName(dv), ledgerRow: null, $"No mapping is implemented from {SourceName(dv)} to FHIR '{targetFhirType}'."),
        };
    }

    public ConversionResult<object> ToOpenEhr(FhirValue value, string targetRmType, ConversionOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRmType);
        ArgumentNullException.ThrowIfNull(options);

        if (!ConversionOptions.IsSupported(value.FhirVersion))
        {
            return Fatal<object>(value.FhirType, ledgerRow: null, $"FHIR version {value.FhirVersion} is not supported; supported versions are R4 and R5.");
        }

        return (value.FhirType, targetRmType) switch
        {
            (FhirBoolean, RmDvBoolean) => BooleanToOpenEhr(value),
            (FhirCoding, RmCodePhrase) => CodingToCodePhrase(value, options),
            (FhirCoding, RmDvCodedText) => CodingToCodedText(value, options),
            (FhirCodeableConcept, RmDvCodedText) => CodeableConceptToCodedText(value, options),
            (FhirCode, RmCodePhrase) => CodeToCodePhrase(value, options),
            (FhirCode, RmDvCodedText) => CodeToCodedText(value, options),
            (FhirIdentifier, RmDvCodedText) => IdentifierToCodedText(value, options),
            (FhirCoding, RmTermMapping) => CodingToTermMapping(value, options),
            (FhirCodeableConcept, RmNullFlavour) => CodeableConceptToNullFlavour(value, options),
            (FhirExtension, RmNullFlavour) => ExtensionToNullFlavour(value, options),
            (FhirCoding, RmDvText) => CodingToText(value),
            (FhirCodeableConcept, RmDvText) => CodeableConceptToText(value),
            (FhirString or FhirMarkdown, RmDvText) => TextToOpenEhr(value),
            (FhirQuantity, RmDvQuantity) => QuantityToOpenEhr(value, FullQuantity),
            (FhirSimpleQuantity, RmDvQuantity) => QuantityToOpenEhr(value, SimpleQuantity),
            (FhirMoney, RmDvQuantity) => MoneyToOpenEhr(value),
            (FhirCount, RmDvCount) => CountToOpenEhr(value),
            (FhirInteger or FhirUnsignedInt or FhirPositiveInt, RmInteger) => IntegerToOpenEhr(value),
            (FhirRatio, RmDvProportion) => ProportionToOpenEhr(value),
            (FhirRange, RmDvInterval or "DV_INTERVAL<DV_QUANTITY>" or "DV_INTERVAL<DV_COUNT>") => RangeToOpenEhr(value, targetRmType),
            (FhirPeriod, RmDvInterval or "DV_INTERVAL<DV_DATE_TIME>" or "DV_INTERVAL<DV_DATE>") => PeriodToOpenEhr(value, targetRmType),
            (FhirDate or FhirDateTime, RmDvDate) => DateToOpenEhr(value),
            (FhirTime, RmDvTime) => TimeToOpenEhr(value),
            (FhirDate or FhirDateTime or FhirInstant, RmDvDateTime) => DateTimeToOpenEhr(value),
            (FhirDuration, RmDvDuration) => DurationToOpenEhr(value),
            (FhirIdentifier, RmDvIdentifier) => IdentifierToOpenEhr(value),
            (FhirUri or FhirUrl or FhirCanonical or FhirOid or FhirUuid, RmDvUri or RmDvEhrUri) => UriToOpenEhr(value, targetRmType),
            (FhirAttachment, RmDvMultimedia) => AttachmentToOpenEhr(value),
            (FhirString, RmDvParsable) => ParsableToOpenEhr(value),
            _ => Fatal<object>(value.FhirType, ledgerRow: null, $"No mapping is implemented from FHIR '{value.FhirType}' to {targetRmType}."),
        };
    }

    /// <summary>A produced value: lossless without issues, lossy with them.</summary>
    private static ConversionResult<T> Converted<T>(T value, IReadOnlyList<ConversionIssue> issues)
        where T : class =>
        new(value, issues.Count == 0 ? Fidelity.Lossless : Fidelity.Lossy, issues);

    /// <summary>A result that produced nothing because of the source field at <paramref name="path"/>.</summary>
    private static ConversionResult<T> Fatal<T>(string path, string? ledgerRow, string message)
        where T : class =>
        new(null, Fidelity.Unmapped, [new ConversionIssue(path, ConversionIssueSeverity.Fatal, ledgerRow, message)]);

    /// <summary>The fatal result for FHIR JSON whose shape does not match its declared type.</summary>
    /// <param name="expected">The expected shape, completing "FHIR {type} must be ...", for example "a JSON boolean".</param>
    private static ConversionResult<object> Malformed(FhirValue source, string ledgerRow, string expected) =>
        Fatal<object>(source.FhirType, ledgerRow, $"FHIR {source.FhirType} must be {expected} but was {JsonKind(source)}.");

    /// <summary>
    /// One warning per member of a primitive's <c>_name</c> element (<c>id</c>, <c>extension</c>): the RM
    /// has nowhere to carry them unless a family maps them explicitly.
    /// </summary>
    private static List<ConversionIssue> UncarriedPrimitiveElement(FhirValue source, string targetRmType)
    {
        List<ConversionIssue> issues = [];
        if (source.PrimitiveElement is null)
        {
            return issues;
        }

        foreach (var (name, _) in source.PrimitiveElement)
        {
            issues.Add(new ConversionIssue(
                $"{source.FhirType}.{name}",
                ConversionIssueSeverity.Warning,
                ledgerRow: null,
                $"FHIR {source.FhirType}.{name} has no {targetRmType} counterpart and was not carried."));
        }

        return issues;
    }

    private static string JsonKind(FhirValue source) => source.Value.GetValueKind() switch
    {
        JsonValueKind.True or JsonValueKind.False => "Boolean",
        var kind => kind.ToString(),
    };

    /// <summary>The RM type name of a registered RM object (NULL_FLAVOUR for <see cref="NullFlavour"/>), otherwise its CLR type name.</summary>
    private static string SourceName(object dv) =>
        dv is NullFlavour ? RmNullFlavour
        : RmTypeRegistry.TryGetByClrType(dv.GetType(), out var info) ? info.RmName
        : dv.GetType().FullName ?? dv.GetType().Name;
}
