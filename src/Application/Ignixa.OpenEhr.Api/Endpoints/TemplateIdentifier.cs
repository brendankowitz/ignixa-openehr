// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>The <c>return=identifier</c> body of a template upload (ITS-REST 1.1.0 definition API, <c>TemplateIdentifier</c>).</summary>
/// <param name="TemplateId">The uploaded template's id.</param>
public sealed record TemplateIdentifier([property: JsonPropertyName("template_id")] string TemplateId);
