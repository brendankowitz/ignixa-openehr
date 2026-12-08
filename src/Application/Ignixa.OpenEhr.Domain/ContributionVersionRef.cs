// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// A version committed by a contribution and the kind of its versioned object, which is what a CONTRIBUTION's
/// <c>versions[]</c> OBJECT_REF needs without reading the version. ITS-REST (EHR API, CONTRIBUTION example) renders it
/// with <c>id</c> the version uid (an OBJECT_VERSION_ID), <c>namespace</c> <c>local</c> and <c>type</c> the type of
/// the versioned content: <c>COMPOSITION</c> for <see cref="VersionedObjectKind.Composition"/> and <c>EHR_STATUS</c> for
/// <see cref="VersionedObjectKind.EhrStatus"/>, not VERSIONED_COMPOSITION or VERSIONED_EHR_STATUS (the id names a
/// version, not the versioned object).
/// </summary>
public sealed record ContributionVersionRef(ObjectVersionId Uid, VersionedObjectKind Kind);
