// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>A converter that returns one fixed result and records what it was asked.</summary>
internal sealed class StubConverter(ConversionResult<FhirValue> result) : IDataTypeConverter
{
    public ConversionResult<FhirValue> Result { get; } = result;

    public List<(string RmType, string FhirType)> Requests { get; } = [];

    public ConversionResult<FhirValue> ToFhir(object dv, string targetFhirType, ConversionOptions options)
    {
        Requests.Add((RmTypeRegistry.TryGetByClrType(dv.GetType(), out var info) ? info.RmName : dv.GetType().Name, targetFhirType));
        return Result;
    }

    public ConversionResult<object> ToOpenEhr(FhirValue value, string targetRmType, ConversionOptions options) => throw new NotSupportedException();
}
