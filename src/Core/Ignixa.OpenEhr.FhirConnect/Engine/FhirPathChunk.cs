// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>One element step of a FHIR path with the calls after it; <paramref name="Element"/> is null for calls on the anchor itself.</summary>
internal sealed record FhirPathChunk(string? Element, string Text);
