// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>The real converter, except for the FHIR target types <paramref name="replace"/> answers.</summary>
internal sealed class OverridingConverter(Func<string, ConversionResult<FhirValue>?> replace) : IDataTypeConverter
{
    private readonly DataTypeConverter _inner = new();

    public ConversionResult<FhirValue> ToFhir(object dv, string targetFhirType, ConversionOptions options) =>
        replace(targetFhirType) ?? _inner.ToFhir(dv, targetFhirType, options);

    public ConversionResult<object> ToOpenEhr(FhirValue value, string targetRmType, ConversionOptions options) => throw new NotSupportedException();
}
