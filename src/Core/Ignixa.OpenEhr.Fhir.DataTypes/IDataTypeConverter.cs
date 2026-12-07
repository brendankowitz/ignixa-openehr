// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Converts single data values between the openEHR RM (DV_* and related types) and FHIR data types,
/// following the HL7 openEHR data-type mapping IG field tables (contract C-DT@1).
/// </summary>
/// <remarks>
/// Mapping-level problems (no mapping for the pair, malformed input, information that cannot be
/// carried) are reported in the result and never thrown. Only caller errors, such as null arguments, throw.
/// </remarks>
public interface IDataTypeConverter
{
    /// <summary>Converts an RM value to the FHIR type <paramref name="targetFhirType"/>.</summary>
    /// <param name="dv">A typed RM value, for example a <c>DvBoolean</c>.</param>
    /// <param name="targetFhirType">The FHIR type name to produce, for example <c>boolean</c>.</param>
    /// <param name="options">The conversion policy, including the FHIR version written.</param>
    ConversionResult<FhirValue> ToFhir(object dv, string targetFhirType, ConversionOptions options);

    /// <summary>Converts a FHIR value to a typed RM value of <paramref name="targetRmType"/>.</summary>
    /// <param name="value">The FHIR value; its own <see cref="FhirValue.FhirVersion"/> governs how it is read.</param>
    /// <param name="targetRmType">The RM type name to produce, for example <c>DV_BOOLEAN</c>.</param>
    /// <param name="options">The conversion policy.</param>
    /// <returns>A result whose value, when present, is a typed RM instance (for example a <c>DvBoolean</c>).</returns>
    ConversionResult<object> ToOpenEhr(FhirValue value, string targetRmType, ConversionOptions options);
}
