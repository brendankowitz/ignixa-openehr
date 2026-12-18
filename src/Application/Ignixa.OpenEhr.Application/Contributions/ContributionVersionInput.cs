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
/// ignored, except a FOLDER, which is <see cref="OpenEhrProblem.Invalid"/> for every change type: a contribution carries no
/// directory version). The handler commits its own copy of <see cref="Data"/> with <c>uid</c> set to the version uid; an
/// EHR_STATUS must carry its own <c>subject</c> (a missing one is <see cref="OpenEhrProblem.Invalid"/>, never
/// defaulted). The caller's object is not changed; the committed
/// content is the <see cref="Versioning.VersionView.Data"/> of the version, read back by its version uid.
/// </summary>
public sealed record ContributionVersionInput(Locatable? Data, ObjectVersionId? PrecedingVersionUid, AuditInput Audit);