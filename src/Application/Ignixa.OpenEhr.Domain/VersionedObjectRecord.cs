// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain;

/// <summary>A VERSIONED_OBJECT as stored: the uid shared by all versions of one composition or EHR_STATUS.</summary>
public sealed record VersionedObjectRecord(Guid Uid, Guid EhrId, VersionedObjectKind Kind, DateTimeOffset TimeCreated);
