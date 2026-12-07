// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>The <c>TERMINOLOGY_ID</c> of an error item's defining code.</summary>
/// <param name="Value">The terminology name, for example <c>local</c>.</param>
public sealed record OpenEhrTerminologyId([property: JsonPropertyName("value")] string Value);
