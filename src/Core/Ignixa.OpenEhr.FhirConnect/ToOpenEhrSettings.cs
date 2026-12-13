// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// Settings of the FHIR → openEHR direction of a <see cref="FhirConnectEngine"/> (<see cref="FhirConnectEngine.ToOpenEhr(Ignixa.Serialization.SourceNodes.ResourceJsonNode, string, Ignixa.OpenEhr.Paths.ConstructionContext)"/>).
/// Immutable; derive variants with <c>with</c>.
/// </summary>
public sealed record ToOpenEhrSettings
{
    /// <summary>The data-type converters' defaults.</summary>
    public static ToOpenEhrSettings Default { get; } = new();

    /// <summary>
    /// The policy every FHIR value is converted with (C-DT@1 <c>ToOpenEhr</c>). Its <see cref="ConversionOptions.FhirVersion"/>
    /// is not used: the source is always read as R4. <see cref="ConversionOptions.TemplateTerminologyId"/> is replaced, per
    /// value, by the terminology of the coded constraint the value is written to, when the template names one.
    /// </summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    public ConversionOptions ConversionOptions
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    } = ConversionOptions.Default;
}
