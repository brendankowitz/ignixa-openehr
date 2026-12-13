// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The <c>return=identifier</c> body of an EHR API write (ITS-REST 1.1.0, schema <c>Identifier</c>, and the overview's
/// "Prefer only identifier"): one <c>uid</c>, the EHR id of a created EHR or the version uid of a committed version.
/// </summary>
/// <param name="Uid">The identifier of the affected resource.</param>
public sealed record ResourceIdentifier([property: JsonPropertyName("uid")] string Uid);
