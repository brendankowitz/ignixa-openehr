// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The real converter for FHIR → openEHR, counting its calls and optionally adding one issue of the caller's choosing to
/// every result (a caller-supplied converter whose issue fields the engine must not trust).
/// </summary>
internal sealed class InboundConverter(ConversionIssue? extra = null) : IDataTypeConverter
{
    private readonly DataTypeConverter _inner = new();

    /// <summary>Gets the number of <see cref="ToOpenEhr"/> calls made.</summary>
    public int Calls { get; private set; }

    public ConversionResult<FhirValue> ToFhir(object dv, string targetFhirType, ConversionOptions options) => _inner.ToFhir(dv, targetFhirType, options);

    public ConversionResult<object> ToOpenEhr(FhirValue value, string targetRmType, ConversionOptions options)
    {
        Calls++;
        var result = _inner.ToOpenEhr(value, targetRmType, options);
        return extra is null || result.Value is null
            ? result
            : new ConversionResult<object>(result.Value, Fidelity.Lossy, [.. result.Issues, extra]);
    }
}
