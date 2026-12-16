// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// One resource version of a history page, as <see cref="FhirHistoryWalker"/> read it: its identity, which is all the
/// walker interprets of it, and the resource as raw UTF-8 JSON for the engine (and for the version its subject reference
/// names, which hydration reads: <see cref="FhirHydrationBundle.SubjectVersion"/>).
/// </summary>
/// <param name="Operation">What the entry did to the resource.</param>
/// <param name="ResourceType">The resource type: a FHIR type name.</param>
/// <param name="LogicalId">The logical id: a FHIR id.</param>
/// <param name="VersionId">The version id: a FHIR id; the receipt key's version.</param>
/// <param name="LastUpdated">When the version was made; the window's ordering key.</param>
/// <param name="Resource">The resource as it appeared in the page, raw UTF-8 JSON; empty for a delete.</param>
/// <param name="HasForeignFullUrl">
/// Whether the entry has a <c>fullUrl</c> that is not exactly the source's URL of this resource,
/// <c>{SourceBaseUrl}/{type}/{id}</c> or <c>{SourceBaseUrl}/{type}/{id}/_history/{versionId}</c>, absolute or relative to
/// the source's base URL: the entry claims a resource of another server (or another resource), so the run fails it
/// without committing it or recording anything on the receipt its key names.
/// </param>
internal sealed record FhirHistoryEntry(
    FhirHistoryOperation Operation,
    string ResourceType,
    string LogicalId,
    string VersionId,
    DateTimeOffset LastUpdated,
    ReadOnlyMemory<byte> Resource,
    bool HasForeignFullUrl);
