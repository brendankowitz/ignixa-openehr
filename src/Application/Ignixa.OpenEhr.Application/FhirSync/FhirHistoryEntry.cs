// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// One resource version of a history page, as <see cref="FhirHistoryWalker"/> read it: its identity, which is all the
/// host interprets of it, and the resource as raw UTF-8 JSON for the engine.
/// </summary>
/// <param name="Operation">What the entry did to the resource.</param>
/// <param name="ResourceType">The resource type: a FHIR type name.</param>
/// <param name="LogicalId">The logical id: a FHIR id.</param>
/// <param name="VersionId">The version id: a FHIR id; the receipt key's version.</param>
/// <param name="LastUpdated">When the version was made; the window's ordering key.</param>
/// <param name="Resource">The resource as it appeared in the page, raw UTF-8 JSON; empty for a delete.</param>
internal sealed record FhirHistoryEntry(
    FhirHistoryOperation Operation,
    string ResourceType,
    string LogicalId,
    string VersionId,
    DateTimeOffset LastUpdated,
    ReadOnlyMemory<byte> Resource);
