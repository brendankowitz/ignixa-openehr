// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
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

    /// <summary>
    /// The security labels the destination carries: a source resource is converted only when every label of its
    /// <c>meta.security</c> is in this set, and otherwise it is withheld whole (<c>resource-withheld</c>, see the feature
    /// matrix). Empty by default, so the engine fails closed. A host owns the list; a label is never carried by default.
    /// </summary>
    /// <remarks>
    /// The set is copied when assigned, so a caller's later changes to its own collection do not reach the settings or an
    /// engine built from them. Matching is exact (see <see cref="SecurityLabel"/>). A label whose system or code carries a
    /// primitive extension (<c>_system</c>, <c>_code</c>), or that carries an extension of its own, is not carried even when
    /// its system and code are listed, because the extension may qualify what the label means. A label with no system or
    /// no code is never carried.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    /// <exception cref="ArgumentException">Set to a collection with a null label.</exception>
    public IReadOnlySet<SecurityLabel> CarriedSecurityLabels
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Any(label => label is null))
            {
                throw new ArgumentException("The security labels hold a null label.", nameof(value));
            }

            field = value.ToFrozenSet();
        }
    } = FrozenSet<SecurityLabel>.Empty;
}
