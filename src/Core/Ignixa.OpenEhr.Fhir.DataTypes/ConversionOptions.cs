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

    /// <summary>Whether the converters read and write <paramref name="version"/>.</summary>
    internal static bool IsSupported(FhirVersion version) => version is FhirVersion.R4 or FhirVersion.R5;
}
