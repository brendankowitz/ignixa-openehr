// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// One FHIR data-type value in its JSON form: a primitive's JSON value (<c>true</c>, <c>"text"</c>, <c>42</c>)
/// or a complex type's object.
/// </summary>
/// <remarks>
/// The JSON nodes are held by reference, not copied, and the type has reference equality; compare
/// values with <see cref="JsonNode.DeepEquals(JsonNode?, JsonNode?)"/>.
/// </remarks>
public sealed class FhirValue
{
    /// <param name="fhirType">The FHIR type name, for example <c>boolean</c>, <c>Quantity</c> or <c>CodeableConcept</c>.</param>
    /// <param name="fhirVersion">The FHIR version the JSON follows.</param>
    /// <param name="value">The value's JSON.</param>
    /// <param name="primitiveElement">
    /// For a primitive, the JSON of its <c>_name</c> sibling (its <c>id</c> and <c>extension</c>), if present.
    /// </param>
    public FhirValue(string fhirType, FhirVersion fhirVersion, JsonNode value, JsonObject? primitiveElement)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fhirType);
        ArgumentNullException.ThrowIfNull(value);
        FhirType = fhirType;
        FhirVersion = fhirVersion;
        Value = value;
        PrimitiveElement = primitiveElement;
    }

    public string FhirType { get; }

    public FhirVersion FhirVersion { get; }

    public JsonNode Value { get; }

    public JsonObject? PrimitiveElement { get; }
}
