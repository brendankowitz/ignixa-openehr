// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>A VERSIONED_COMPOSITION or VERSIONED_EHR_STATUS: the object shared by all versions.</summary>
public sealed record VersionedObjectView(Guid Uid, Guid EhrId, DateTimeOffset TimeCreated);