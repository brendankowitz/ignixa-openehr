// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The context <c>profile</c>: the FHIR profile (<c>meta.profile</c>) and its version.</summary>
public sealed record ContextProfile(string? Url, string? Version);
