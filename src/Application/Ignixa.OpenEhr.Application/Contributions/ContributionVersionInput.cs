// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// One version of a contribution to commit. Its <c>commit_audit</c> change type is required and decides the operation:
/// 249 (creation) creates a composition, 250/251/252 (amendment, modification, synthesis) update a composition or the
/// EHR_STATUS named by <see cref="PrecedingVersionUid"/>, and 523 (deleted) deletes a composition (<see cref="Data"/> is
/// ignored). The handler commits a copy of <see cref="Data"/> with the new version uid; the caller's object is not
/// changed.
/// </summary>
public sealed record ContributionVersionInput(Locatable? Data, ObjectVersionId? PrecedingVersionUid, AuditInput Audit);