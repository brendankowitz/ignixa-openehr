// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The <c>metadata</c> header; <paramref name="Name"/> is how other files refer to this one.</summary>
public sealed record MappingMetadata(string Name, string Version);
