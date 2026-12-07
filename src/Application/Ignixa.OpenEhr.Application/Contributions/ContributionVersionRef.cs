// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// A version committed by a contribution. <see cref="Kind"/> lets the Api render the OBJECT_REF type
/// (VERSIONED_COMPOSITION or VERSIONED_EHR_STATUS).
/// </summary>
public sealed record ContributionVersionRef(ObjectVersionId Uid, VersionedObjectKind Kind);