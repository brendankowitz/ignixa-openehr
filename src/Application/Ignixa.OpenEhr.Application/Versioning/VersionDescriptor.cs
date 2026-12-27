// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// What planning reads of one version besides its content, captured once from the caller's objects: the preceding version
/// uid as text, the operation (the command's own, or the one a contribution version's change type names) and the audit
/// as <see cref="CommitAudits"/> resolves it (the server's own copies, or the request errors). A command whose every
/// attempt plans again (see <see cref="TemplateCheckedCommit"/>) captures its descriptors before its first await, so a
/// retry plans the version the request named however the caller changes its objects meanwhile. Immutable.
/// </summary>
internal sealed class VersionDescriptor
{
    private readonly string? _precedingVersionUid;
    private readonly bool _hasPreceding;

    private VersionDescriptor(ObjectVersionId? precedingVersionUid, OpenEhrResult<VersionOperation> operation, OpenEhrResult<VersionAudit>? audit)
    {
        _hasPreceding = precedingVersionUid is not null;
        _precedingVersionUid = precedingVersionUid?.Value;
        Operation = operation;
        Audit = audit;
    }

    /// <summary>Gets the operation, or the request errors of a change type that names none.</summary>
    public OpenEhrResult<VersionOperation> Operation { get; }

    /// <summary>Gets the resolved audit for <see cref="Operation"/>, or its request errors; null exactly when there is no operation.</summary>
    public OpenEhrResult<VersionAudit>? Audit { get; }

    /// <summary>Gets a fresh copy of the preceding version uid as captured, or null when the version named none.</summary>
    public ObjectVersionId? PrecedingVersionUid => _hasPreceding ? new ObjectVersionId { Value = _precedingVersionUid } : null;

    /// <summary>Captures a version of the command's own <paramref name="operation"/>.</summary>
    public static VersionDescriptor For(VersionOperation operation, ObjectVersionId? precedingVersionUid, AuditInput audit) =>
        new(precedingVersionUid, operation, CommitAudits.ForVersion(operation, audit));

    /// <summary>Captures a contribution version, whose required change type names its operation.</summary>
    public static VersionDescriptor ForContributionVersion(ObjectVersionId? precedingVersionUid, AuditInput audit)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return ForContributionVersion(precedingVersionUid, audit, CommitAudits.OperationOf(audit.ChangeType));
    }

    /// <summary>
    /// Captures a contribution version whose <paramref name="operation"/> <see cref="CommitAudits.OperationOf"/> has already
    /// decided from its change type: a command admits its versions by their operations before it pays for their audits.
    /// </summary>
    public static VersionDescriptor ForContributionVersion(ObjectVersionId? precedingVersionUid, AuditInput audit, OpenEhrResult<VersionOperation> operation)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return new(precedingVersionUid, operation, operation.IsSuccess ? CommitAudits.ForVersion(operation.Value, audit) : null);
    }
}
