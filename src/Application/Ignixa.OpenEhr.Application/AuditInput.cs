// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// The caller-supplied parts of a commit audit (from the <c>openehr-audit-details</c> and <c>openehr-version</c>
/// headers, or a contribution body), already parsed by the Api. Absent parts take the server defaults: the change type
/// and lifecycle state follow the operation, and the committer is <see cref="OpenEhrApplicationOptions.DefaultCommitterName"/>.
/// A supplied committer and description must satisfy the RM's mandatory attributes and have a canonical JSON form (else
/// <see cref="OpenEhrProblem.Invalid"/>); the server commits its own copies, so the caller's objects are neither changed
/// nor kept.
/// The <c>system_id</c> and <c>time_committed</c> are always set by the server, so they have no input here: the
/// tenant's system id is stamped even where the openEHR REST API lets a client send one (a contribution's audit), which
/// is a deliberately narrower contract.
/// </summary>
public sealed record AuditInput(
    PartyProxy? Committer = null,
    DvText? Description = null,
    DvCodedText? ChangeType = null,
    DvCodedText? LifecycleState = null)
{
    /// <summary>Gets an input that supplies nothing, so every part takes its default.</summary>
    public static AuditInput Empty { get; } = new();
}