// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>The <c>path='literal'</c> of a <c>where()</c> step: written into the occurrence it created once that occurrence gets content.</summary>
/// <param name="Path">The non-choice elements from the occurrence down to a primitive.</param>
/// <param name="PathText">The dotted path as written, which identifies the discriminator.</param>
/// <param name="Value">The literal converted to the primitive's JSON form.</param>
internal sealed record Discriminator(IReadOnlyList<FhirElement> Path, string PathText, JsonValue Value);
