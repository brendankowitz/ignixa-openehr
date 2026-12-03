// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>A mapping's <c>reference</c>: mappings applied to the referenced resource of <paramref name="ResourceType"/>.</summary>
public sealed record ReferenceMapping(string ResourceType, IReadOnlyList<Mapping> Mappings);
