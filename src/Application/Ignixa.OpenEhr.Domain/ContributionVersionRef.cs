// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// A version committed by a contribution and the kind of its versioned object, which is what a CONTRIBUTION's
/// OBJECT_REF needs (type VERSIONED_COMPOSITION or VERSIONED_EHR_STATUS) without reading the version.
/// </summary>
public sealed record ContributionVersionRef(ObjectVersionId Uid, VersionedObjectKind Kind);
