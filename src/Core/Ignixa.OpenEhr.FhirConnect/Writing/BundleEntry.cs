// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One entry: a copied resource or an inline writer, with its origin and validated identity.</summary>
internal sealed record BundleEntry(JsonObject? Resource, FhirTargetWriter? Inline, FhirWriteOrigin Origin, string? LogicalId, BundleFullUrl? FullUrl, bool OmitResourceId = false);
