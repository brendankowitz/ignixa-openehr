// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Ingestion;

/// <summary>Links a source resource to the openEHR versioned object (in an EHR) its latest version was mapped to.</summary>
public sealed record SourceAssociation(SourceResourceKey Key, Guid EhrId, Guid VersionedObjectUid);
