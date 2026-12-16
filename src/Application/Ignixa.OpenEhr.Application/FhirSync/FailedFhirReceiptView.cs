// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>A FHIR source version the sync job gave up on.</summary>
/// <param name="Key">The source version: the tenant's source base URL, the resource type, logical id and version id.</param>
/// <param name="Attempts">How many attempts failed.</param>
/// <param name="LastError">
/// Why the last attempt failed: one of the sync job's fixed sentences, never the source's or the engine's text.
/// </param>
public sealed record FailedFhirReceiptView(SourceVersionKey Key, int Attempts, string? LastError);
