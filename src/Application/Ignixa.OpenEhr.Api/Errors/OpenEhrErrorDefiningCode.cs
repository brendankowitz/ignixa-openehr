// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>The <c>CODE_PHRASE</c> of an error item.</summary>
/// <param name="TerminologyId">The terminology the code belongs to.</param>
/// <param name="CodeString">The code within the terminology.</param>
public sealed record OpenEhrErrorDefiningCode(
    [property: JsonPropertyName("terminology_id")] OpenEhrTerminologyId TerminologyId,
    [property: JsonPropertyName("code_string")] string CodeString);
