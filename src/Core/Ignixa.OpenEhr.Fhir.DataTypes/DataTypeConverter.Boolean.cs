// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>Boolean data: IG mapping <c>dv-boolean-to-boolean</c>, lossless in both directions.</summary>
public sealed partial class DataTypeConverter
{
    private const string FhirBoolean = "boolean";
    private const string RmDvBoolean = "DV_BOOLEAN";
    private const string BooleanValueRow = "dv-boolean-to-boolean#dv-boolean.value";

    private static ConversionResult<FhirValue> BooleanToFhir(DvBoolean source, ConversionOptions options) =>
        Converted(new FhirValue(FhirBoolean, options.FhirVersion, JsonValue.Create(source.Value), primitiveElement: null), []);

    private static ConversionResult<object> BooleanToOpenEhr(FhirValue source)
    {
        var kind = source.Value.GetValueKind();
        if (kind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return Malformed(source, BooleanValueRow, "a JSON boolean");
        }

        return Converted<object>(new DvBoolean { Value = kind == JsonValueKind.True }, UncarriedPrimitiveElement(source, RmDvBoolean));
    }
}
