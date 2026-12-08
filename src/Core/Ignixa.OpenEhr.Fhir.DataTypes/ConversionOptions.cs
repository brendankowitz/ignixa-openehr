// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Conversion policy: the choices the IG leaves open. Immutable; derive variants with <c>with</c>.
/// </summary>
public sealed record ConversionOptions
{
    /// <summary>R4 output with every IG-open policy at its documented default.</summary>
    public static ConversionOptions Default { get; } = new();

    /// <summary>The FHIR version <see cref="IDataTypeConverter.ToFhir"/> writes: R4 (the default) or R5.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a version other than R4 or R5.</exception>
    public FhirVersion FhirVersion
    {
        get;
        init => field = IsSupported(value)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "Only FHIR R4 and R5 are supported.");
    } = FhirVersion.R4;

    /// <summary>How a Coding.version is carried in CODE_PHRASE.terminology_id. Default: dropped and reported.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to an undefined value.</exception>
    public TerminologyIdVersionFormat TerminologyIdVersionFormat
    {
        get;
        init => field = Defined(value);
    } = TerminologyIdVersionFormat.None;

    /// <summary>What a Coding without a system becomes. Default: terminology_id <c>unknown</c>, reported.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to an undefined value.</exception>
    public AbsentCodingSystemPolicy AbsentCodingSystem
    {
        get;
        init => field = Defined(value);
    } = AbsentCodingSystemPolicy.Placeholder;

    /// <summary>
    /// The terminology the target template binds a DV_CODED_TEXT to, if any. The first CodeableConcept coding
    /// whose system equals it (ordinally) becomes defining_code, ahead of a <c>userSelected</c> coding and the
    /// first coding. A bare FHIR <c>code</c> primitive carries no system, so reading one as a CODE_PHRASE or
    /// DV_CODED_TEXT uses this value, verbatim, as terminology_id; without it that conversion is unmapped.
    /// Default: none.
    /// </summary>
    public string? TemplateTerminologyId { get; init; }

    /// <summary>
    /// The text a bare FHIR <c>code</c> primitive, or an <c>Identifier</c>, becomes as <c>DV_CODED_TEXT.value</c>,
    /// which neither can carry itself. Used only for DV_CODED_TEXT; when null or empty the code (or
    /// Identifier.value) is written as the text and reported. Default: none.
    /// </summary>
    public string? PrimitiveCodeText { get; init; }

    /// <summary>
    /// Whether a CodeableConcept's defining coding takes <c>DV_CODED_TEXT.value</c> as its display when
    /// defining_code has no preferred term. Default: preferred term only.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to an undefined value.</exception>
    public CodingDisplayPolicy CodingDisplay
    {
        get;
        init => field = Defined(value);
    } = CodingDisplayPolicy.PreferredTermOnly;

    /// <summary>
    /// Whether <c>Quantity.unit</c> takes the coded <c>units</c> when <c>units_display_name</c> is absent or blank.
    /// Default: display name only.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to an undefined value.</exception>
    public QuantityUnitPolicy QuantityUnit
    {
        get;
        init => field = Defined(value);
    } = QuantityUnitPolicy.DisplayNameOnly;

    /// <summary>The null flavour data-absent-reason <c>asked-declined</c> becomes. Default: masked (272).</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to an undefined value.</exception>
    public NullFlavourCode AskedDeclinedNullFlavour
    {
        get;
        init => field = Defined(value);
    } = NullFlavourCode.Masked;

    /// <summary>The null flavour data-absent-reason <c>not-permitted</c> becomes. Default: masked (272).</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to an undefined value.</exception>
    public NullFlavourCode NotPermittedNullFlavour
    {
        get;
        init => field = Defined(value);
    } = NullFlavourCode.Masked;

    /// <summary>Whether the converters read and write <paramref name="version"/>.</summary>
    internal static bool IsSupported(FhirVersion version) => version is FhirVersion.R4 or FhirVersion.R5;

    private static T Defined<T>(T value)
        where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, $"{value} is not a defined {typeof(T).Name}.");
}
