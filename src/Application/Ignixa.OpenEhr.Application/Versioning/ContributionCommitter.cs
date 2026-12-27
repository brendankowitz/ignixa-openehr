// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Commits validated <see cref="VersionPlan"/>s as one contribution; shared by every write handler. It checks the
/// preconditions against the store (EHR, modifiability, target, latest version, and for a COMPOSITION update the
/// VERSIONED_COMPOSITION invariants against the version it follows, see <see cref="VersionedCompositionRules"/>), stamps
/// the audits with the system id
/// the caller read once for the command (the one the template check derived the version uids from) and the clock,
/// assigns the version uids (<c>uuid::system_id::N</c>, trunk only) to the content, commits
/// once and maps the <see cref="CommitResult"/>. The store re-checks the preconditions atomically, so a concurrent
/// writer surfaces as the same typed problem and nothing of a rejected contribution is stored. Problem messages name the
/// rule that failed, never a uid the request gave or the store resolved from it; the latest version uid a conflict needs
/// travels as the problem's structured field (the ETag), not in the message.
/// </summary>
internal sealed class ContributionCommitter
{
    /// <summary>The message of the <see cref="OpenEhrProblem.AlreadyExists"/> for a contribution uid already used in the tenant.</summary>
    public const string ContributionUidInUse = "The contribution uid is already used in the tenant.";

    /// <summary>
    /// The message of the <see cref="OpenEhrProblem.AlreadyExists"/> for <see cref="CommitResult.TemplateChanged"/>: a template
    /// the request's COMPOSITIONs were validated against was replaced or deleted before the commit, again after the retry.
    /// </summary>
    public const string TemplateChangedMessage = "The composition's template changed while it was being committed; retry the request.";

    /// <summary>
    /// The message of the <see cref="OpenEhrProblem.AlreadyExists"/> for <see cref="CommitResult.SourcePurged"/>: the FHIR
    /// source (or its Patient) was erased by a physical delete, so the store refuses to ingest it again. It names no source.
    /// </summary>
    public const string SourcePurgedMessage = "The FHIR source was physically deleted from this server and is not ingested again.";

    /// <summary>The message of the <see cref="OpenEhrProblem.AlreadyExists"/> for <see cref="CommitResult.DirectoryAlreadyExists"/>.</summary>
    public const string DirectoryAlreadyExistsMessage = "The EHR already has a directory.";

    /// <summary>
    /// The error of the <see cref="OpenEhrProblem.Invalid"/> for a contribution with more than one FOLDER version: an EHR
    /// has one directory, which one contribution changes at most once.
    /// </summary>
    public const string OneDirectoryChangeMessage = "versions: a contribution can change the EHR's directory only once.";

    private const string StaleMessage = "The preceding version is not the latest version of the versioned object.";

    private const string LastVersionMessage = "The preceding version is the last version a versioned object can have; no version can follow it.";

    private readonly VersionedObjectReader _reader;
    private readonly IVersionedObjectStore _versionedObjects;
    private readonly IOpenEhrUnitOfWork _unitOfWork;
    private readonly bool _statesTemplateRevisions;
    private readonly bool _directorySupported;
    private readonly TimeProvider _timeProvider;
    private readonly string _defaultCommitterName;

    /// <exception cref="ArgumentException"><see cref="OpenEhrApplicationOptions.DefaultCommitterName"/> is empty.</exception>
    public ContributionCommitter(
        IEhrStore ehrs,
        IVersionedObjectStore versionedObjects,
        IOpenEhrUnitOfWork unitOfWork,
        OpenEhrApplicationOptions options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(versionedObjects);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DefaultCommitterName, nameof(options));
        _reader = new VersionedObjectReader(ehrs, versionedObjects);
        _versionedObjects = versionedObjects;
        _unitOfWork = unitOfWork;
        _statesTemplateRevisions = unitOfWork is IEnforcesTemplateRevisions;
        _directorySupported = DirectoryCapability.ForWrites(versionedObjects, unitOfWork) is not null;
        _timeProvider = timeProvider;
        _defaultCommitterName = options.DefaultCommitterName;
    }

    /// <summary>
    /// Creates an EHR with the planned EHR_STATUS as version 1, in one contribution whose audit is the status's. A plan
    /// that failed validation is returned as is. <paramref name="systemId"/> is the tenant's, read once for the command.
    /// </summary>
    public async Task<OpenEhrResult<EhrView>> CreateEhrAsync(
        TenantId tenantId, string systemId, Guid ehrId, OpenEhrResult<VersionPlan> plan, CancellationToken cancellationToken)
    {
        if (!plan.IsSuccess)
        {
            return plan.Problem;
        }

        VersionPlan statusPlan = plan.Value;
        ContributionWrite contribution = PlanNewEhr(systemId, ehrId, statusPlan, composition: null);
        VersionWrite write = contribution.Versions[0];
        OpenEhrResult<ContributionRecord> committed = await CommitAsync(tenantId, contribution, cancellationToken);
        return committed.Map(record => new EhrView(ehrId, systemId, contribution.TimeCommitted, VersionView.From(write, record.Uid)));
    }

    /// <summary>
    /// Commits one planned version as a contribution whose audit is the version's own (a direct write without COMPOSITION
    /// content: an EHR_STATUS update, a composition delete, or a directory create, update or delete; a template-checked
    /// write goes through
    /// <see cref="AttemptAsync"/>). <paramref name="systemId"/> is the tenant's, read once for the command.
    /// </summary>
    public async Task<OpenEhrResult<VersionView>> CommitVersionAsync(
        TenantId tenantId, string systemId, Guid ehrId, OpenEhrResult<VersionPlan> plan, CancellationToken cancellationToken)
    {
        if (!plan.IsSuccess)
        {
            return plan.Problem;
        }

        OpenEhrResult<ContributionWrite> contribution = await PlanContributionAsync(
            tenantId, systemId, ehrId, null, plan.Value.Audit.Audit, [plan.Value], label: null, contentLabel: null, cancellationToken);
        if (!contribution.IsSuccess)
        {
            return contribution.Problem;
        }

        OpenEhrResult<ContributionRecord> committed = await CommitAsync(tenantId, contribution.Value, cancellationToken);
        return committed.Map(record => VersionView.From(contribution.Value.Versions[0], record.Uid));
    }

    /// <summary>
    /// Plans <paramref name="plans"/> as one contribution to an existing EHR with <paramref name="contributionAudit"/> and
    /// <paramref name="contributionUid"/> (a new uid when null) and submits it once. The first failing check of planning
    /// rejects the whole contribution, as a problem; otherwise the store's answer is returned unmapped
    /// (<see cref="ContributionAttempt"/>; <see cref="Map"/> maps it), so a caller can tell
    /// <see cref="CommitResult.TemplateChanged"/> apart and validate again. <paramref name="expectedTemplates"/> are the
    /// revisions the template check validated the COMPOSITIONs against: they are stated as
    /// <see cref="ContributionWrite.ExpectedTemplates"/> when the unit of work declares
    /// <see cref="IEnforcesTemplateRevisions"/>, and not otherwise (the store would ignore them). <paramref name="systemId"/>
    /// is the tenant's, read once for the command: the one the template check derived the version uids from.
    /// </summary>
    public Task<OpenEhrResult<ContributionAttempt>> AttemptAsync(
        TenantId tenantId,
        string systemId,
        Guid ehrId,
        Guid? contributionUid,
        ResolvedAudit contributionAudit,
        IReadOnlyList<VersionPlan> plans,
        IReadOnlyDictionary<string, TemplateRevision> expectedTemplates,
        CancellationToken cancellationToken) =>
        AttemptAsync(
            tenantId,
            systemId,
            ehrId,
            contributionUid,
            contributionAudit,
            plans,
            expectedTemplates,
            beforeSubmit: null,
            label: null,
            contentLabel: null,
            cancellationToken);

    /// <summary>
    /// As the overload without <paramref name="beforeSubmit"/>, which runs once planning against the store has passed
    /// (the EHR, its modifiability, every target and preceding version checked, the version uids assigned to the plans'
    /// copies) and before the contribution is submitted: a problem it returns is the answer, with nothing submitted. So a
    /// stale or missing target is answered as such, never masked by what the step finds. Null for none.
    /// <paramref name="label"/>, when not null, names the plan at each index: an <see cref="OpenEhrProblem.Invalid"/> that
    /// planning finds for one plan (its target already deleted, its last version reached, its kind or content uid not its
    /// target's) has each error prefixed with that plan's label and <c>": "</c>. The EHR's problems, a missing target
    /// (<see cref="OpenEhrProblem.NotFound"/>) and the conflicts, which carry the latest version uid, keep their messages.
    /// <paramref name="contentLabel"/>, when not null, does the same for the <see cref="OpenEhrProblem.Unprocessable"/> that
    /// planning finds for one plan's content against the store (a COMPOSITION update that breaks a VERSIONED_COMPOSITION
    /// invariant, see <see cref="VersionedCompositionRules"/>): a content refusal names its version as the template findings
    /// do, whether or not the request errors found against the store are labelled.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<OpenEhrResult<ContributionAttempt>> AttemptAsync(
        TenantId tenantId,
        string systemId,
        Guid ehrId,
        Guid? contributionUid,
        ResolvedAudit contributionAudit,
        IReadOnlyList<VersionPlan> plans,
        IReadOnlyDictionary<string, TemplateRevision> expectedTemplates,
        Func<OpenEhrProblem?>? beforeSubmit,
        Func<int, string>? label,
        Func<int, string>? contentLabel,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedTemplates);
        OpenEhrResult<ContributionWrite> contribution = await PlanContributionAsync(
            tenantId, systemId, ehrId, contributionUid, contributionAudit, plans, label, contentLabel, cancellationToken);
        if (!contribution.IsSuccess)
        {
            return contribution.Problem;
        }

        if (beforeSubmit?.Invoke() is { } refused)
        {
            return refused;
        }

        ContributionWrite write = WithExpectedTemplates(contribution.Value, expectedTemplates);
        CommitResult result = await _unitOfWork.CommitAsync(tenantId, write, null, cancellationToken);
        return new ContributionAttempt(result, write.Versions);
    }

    /// <summary>
    /// Commits the planned <paramref name="composition"/> (a create or an update) together with
    /// <paramref name="ingestion"/>, the FHIR <c>$commit</c> write, on the precondition that EHR <paramref name="ehrId"/>
    /// still has <paramref name="expectedLink"/>, the whole subject link the caller found it by: its key as
    /// <see cref="ContributionWrite.ExpectedSubject"/> and the link itself as <see cref="ContributionWrite.ExpectedSubjectLink"/>
    /// (C-DOMAIN@2), so an EHR_STATUS change of the link's key, scheme or party type after the caller's checks refuses the
    /// commit. With <paramref name="newEhrStatus"/>, the EHR
    /// <paramref name="ehrId"/> is created with that status in the same contribution, so a refused commit creates no EHR
    /// either; the composition must then be a create, and the EHR, its status and the composition share one commit time
    /// and the status's audit as the contribution audit. Otherwise the EHR must exist, and the preconditions are checked
    /// as for <see cref="AttemptAsync"/>, whose problems a failing check returns. <paramref name="expectedTemplates"/> are
    /// stated as for <see cref="AttemptAsync"/> (null, for a write without COMPOSITION content, states none).
    /// <paramref name="ingestedSource"/> is the FHIR source a write without <paramref name="ingestion"/> ingests (one without
    /// a version id), stated as <see cref="ContributionWrite.IngestedSource"/> so a store that keeps tombstones refuses an
    /// erased one; null with an ingestion write, whose receipt names the source. The store's
    /// answer is returned unmapped
    /// (<see cref="ContributionAttempt"/>): the caller decides what a receipt already committed, an association conflict,
    /// a subject link mismatch, a changed template or a stale version means; <see cref="Map"/> maps the rest.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="composition"/> is not a COMPOSITION plan, or <paramref name="newEhrStatus"/> is not an EHR_STATUS plan
    /// or is given with a composition that is not a create.
    /// </exception>
    public async Task<OpenEhrResult<ContributionAttempt>> CommitIngestionAsync(
        TenantId tenantId,
        string systemId,
        Guid ehrId,
        SubjectLinkIdentity expectedLink,
        VersionPlan? newEhrStatus,
        VersionPlan composition,
        IngestionWrite? ingestion,
        IReadOnlyDictionary<string, TemplateRevision>? expectedTemplates,
        SourceResourceKey? ingestedSource,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedLink);
        ArgumentNullException.ThrowIfNull(composition);

        // An ingestion commits a COMPOSITION. On the existing-EHR path the central FOLDER guard lets a FOLDER through to a
        // unit of work that stores directories, outside the directory requests; PlanNewEhr checks the new-EHR path.
        if (newEhrStatus is null && composition.Kind != VersionedObjectKind.Composition)
        {
            throw new ArgumentException("An ingestion commits a composition only.", nameof(composition));
        }
        OpenEhrResult<ContributionWrite> contribution = newEhrStatus is null
            ? await PlanContributionAsync(
                tenantId, systemId, ehrId, null, composition.Audit.Audit, [composition], label: null, contentLabel: null, cancellationToken)
            : PlanNewEhr(systemId, ehrId, newEhrStatus, composition);
        if (!contribution.IsSuccess)
        {
            return contribution.Problem;
        }

        ContributionWrite write = contribution.Value with
        {
            ExpectedSubject = expectedLink.Key,
            ExpectedSubjectLink = expectedLink,
            IngestedSource = ingestedSource,
        };
        if (expectedTemplates is not null)
        {
            write = WithExpectedTemplates(write, expectedTemplates);
        }

        CommitResult result = await _unitOfWork.CommitAsync(tenantId, write, ingestion, cancellationToken);
        return new ContributionAttempt(result, write.Versions);
    }

    // States the revisions only to a unit of work that enforces them: one that does not would ignore them, and its commits
    // keep the behaviour that predates the precondition.
    private ContributionWrite WithExpectedTemplates(ContributionWrite write, IReadOnlyDictionary<string, TemplateRevision> expectedTemplates) =>
        _statesTemplateRevisions ? write with { ExpectedTemplates = expectedTemplates } : write;

    private async Task<OpenEhrResult<ContributionWrite>> PlanContributionAsync(
        TenantId tenantId,
        string systemId,
        Guid ehrId,
        Guid? contributionUid,
        ResolvedAudit contributionAudit,
        IReadOnlyList<VersionPlan> plans,
        Func<int, string>? label,
        Func<int, string>? contentLabel,
        CancellationToken cancellationToken)
    {
        ThrowIfFolderPlansCannotCommit(plans);
        OpenEhrResult<EhrRecord> ehr = await _reader.GetEhrAsync(tenantId, ehrId, cancellationToken);
        if (!ehr.IsSuccess)
        {
            return ehr.Problem;
        }

        // is_modifiable governs everything in the EHR but its EHR_STATUS, the directory included.
        bool writesContent = plans.Any(p => p.Kind is VersionedObjectKind.Composition or VersionedObjectKind.Folder);
        if (writesContent && !await IsModifiableAsync(tenantId, ehr.Value, cancellationToken))
        {
            return new OpenEhrProblem.NotModifiable(ehrId);
        }

        // Every version this contribution follows is read first, so the commit time can be placed after all of them, and
        // after the EHR's creation (its first contribution), which bounds a version with no predecessor. Reading it also
        // settles the kind of a delete without content (VersionKindSource.Preceding), so each plan is replaced by its
        // resolved one.
        List<VersionPlan> resolved = new(plans.Count);
        List<VersionRecord?> latests = new(plans.Count);
        for (int i = 0; i < plans.Count; i++)
        {
            VersionPlan plan = plans[i];
            OpenEhrResult<(VersionPlan Plan, VersionRecord Latest)>? preceding = plan.Operation == VersionOperation.Create
                ? null
                : await GetPrecedingAsync(tenantId, ehr.Value, plan, cancellationToken);
            if (preceding is { IsSuccess: false })
            {
                return Labelled(preceding.Problem, i, label, contentLabel);
            }

            resolved.Add(preceding?.Value.Plan ?? plan);
            latests.Add(preceding?.Value.Latest);
        }

        // Planning refused a second FOLDER it could see; a delete whose kind only the store showed is refused here, before
        // ContributionWrite's own guard would throw.
        if (resolved.Count(plan => plan.Kind == VersionedObjectKind.Folder) > 1)
        {
            return new OpenEhrProblem.Invalid([OneDirectoryChangeMessage]);
        }

        DateTimeOffset? latestPreceding = latests.Max(l => l?.TimeCommitted);
        Stamp stamp = NewStamp(
            systemId, latestPreceding > ehr.Value.TimeCreated ? latestPreceding.Value : ehr.Value.TimeCreated);
        List<VersionWrite> writes = [.. resolved.Select((plan, i) => latests[i] is { } latest
            ? NextVersion(plan, latest, stamp)
            : NewVersion(plan, stamp))];

        // Only now, with every version planned, are the version uids assigned to the plans' copies of the content. A
        // COMPOSITION's copy already has its uid, the same one: the template check validated it as it is stored.
        writes.ForEach(AssignUid);

        // The check above answers early; the store repeats it atomically (a contribution with a composition always
        // requires a modifiable EHR), so a status change since then is still caught.
        return new ContributionWrite(
            contributionUid ?? Guid.NewGuid(),
            ehrId,
            ToAuditDetails(contributionAudit, stamp),
            stamp.Time,
            writes);
    }

    // A plan's own errors found against the store carry its label when the caller labels them: an Invalid with label, an
    // Unprocessable (a content refusal: a VERSIONED_COMPOSITION invariant) with contentLabel. Every other problem keeps its
    // message.
    private static OpenEhrProblem Labelled(OpenEhrProblem problem, int index, Func<int, string>? label, Func<int, string>? contentLabel) =>
        problem switch
        {
            OpenEhrProblem.Invalid invalid when label is not null =>
                new OpenEhrProblem.Invalid([.. invalid.Errors.Select(e => $"{label(index)}: {e}")]),
            OpenEhrProblem.Unprocessable unprocessable when contentLabel is not null =>
                new OpenEhrProblem.Unprocessable([.. unprocessable.Errors.Select(e => $"{contentLabel(index)}: {e}")]),
            _ => problem,
        };

    // Programmer errors, checked before anything is read: the directory and contribution handlers refuse a storage
    // without the directory capability (501) for a FOLDER their requests name, and the directory handlers an EHR without a
    // directory (404), before they commit, so a FOLDER plan reaches here only for a unit of work that can store it, and a
    // FOLDER update or delete only with the directory it targets (a null target would otherwise be read as the EHR's
    // EHR_STATUS). A contribution delete whose kind only its stored preceding version shows is checked when it is read
    // (GetPrecedingAsync).
    private void ThrowIfFolderPlansCannotCommit(IReadOnlyList<VersionPlan> plans)
    {
        if (!plans.Any(plan => plan.Kind == VersionedObjectKind.Folder))
        {
            return;
        }

        if (!_directorySupported)
        {
            throw new InvalidOperationException("A FOLDER version was planned for a unit of work that does not store directories.");
        }

        if (plans.Any(plan => plan is { Kind: VersionedObjectKind.Folder, TargetUid: null } && plan.Operation != VersionOperation.Create))
        {
            throw new InvalidOperationException("A FOLDER update or delete was planned without the directory it targets.");
        }
    }

    // A new EHR's first contribution: its EHR_STATUS version 1 and, for an ingestion, the composition it is created with.
    // One stamp for all of them, so the composition is committed at the EHR's creation time, never before it.
    private ContributionWrite PlanNewEhr(string systemId, Guid ehrId, VersionPlan statusPlan, VersionPlan? composition)
    {
        // The kinds are this boundary's to enforce: a new EHR's contribution never passes the central FOLDER guard of
        // PlanContributionAsync, so a FOLDER planned as either would otherwise reach a unit of work that stores directories.
        if (statusPlan.Kind != VersionedObjectKind.EhrStatus)
        {
            throw new ArgumentException("A new EHR is created with an EHR_STATUS plan only.", nameof(statusPlan));
        }

        if (composition is { Kind: not VersionedObjectKind.Composition })
        {
            throw new ArgumentException("Only a composition is committed with a new EHR.", nameof(composition));
        }

        if (composition is { Operation: not VersionOperation.Create })
        {
            throw new ArgumentException("A composition committed with a new EHR can only be a create.", nameof(composition));
        }

        Stamp stamp = NewStamp(systemId);
        List<VersionWrite> writes = [NewVersion(statusPlan, stamp)];
        if (composition is not null)
        {
            writes.Add(NewVersion(composition, stamp));
        }

        writes.ForEach(AssignUid);
        return new ContributionWrite(
            Guid.NewGuid(),
            ehrId,
            ToAuditDetails(statusPlan.Audit.Audit, stamp),
            stamp.Time,
            writes,
            new NewEhrWrite(ehrId, stamp.SystemId, stamp.Time));
    }

    private static void AssignUid(VersionWrite write)
    {
        if (write.Data is not null)
        {
            write.Data.Uid = ObjectVersionId.Parse(write.Uid.ToString());
        }
    }

    /// <summary>
    /// Maps a store result to the committed contribution or its problem. <see cref="CommitResult.ReceiptAlreadyCommitted"/>,
    /// <see cref="CommitResult.AssociationConflict"/> and <see cref="CommitResult.SubjectLinkMismatch"/>, which only an
    /// ingestion write or a stated subject precondition can meet, are their writer's to handle and throw here.
    /// <see cref="CommitResult.TemplateChanged"/> is the writer's to retry (see <see cref="TemplateCheckedCommit"/>); mapped,
    /// it is the answer once the retries are spent: <see cref="OpenEhrProblem.AlreadyExists"/> with
    /// <see cref="TemplateChangedMessage"/>, which does not name the template (the request named it).
    /// <see cref="CommitResult.SourcePurged"/>, which only an ingestion meets, is terminal: <see cref="OpenEhrProblem.AlreadyExists"/>
    /// with <see cref="SourcePurgedMessage"/>.
    /// </summary>
    internal static OpenEhrResult<ContributionRecord> Map(CommitResult result) => result switch
    {
        CommitResult.Committed committed => committed.Contribution,
        CommitResult.VersionConflict conflict => new OpenEhrProblem.VersionConflict(conflict.LatestVersionUid, StaleMessage),
        CommitResult.NotLatest notLatest => new OpenEhrProblem.NotLatest(notLatest.LatestVersionUid, StaleMessage),
        // The handler's own check normally answers this first (see GetPrecedingAsync). Unreachable for a contribution's
        // directory delete: GetPrecedingAsync answers it by kind, so only a composition reaches this arm; CommitAsync names
        // the kind of a version it finds deleted.
        CommitResult.AlreadyDeleted => new OpenEhrProblem.Invalid([AlreadyDeleted(VersionedObjectKind.Composition)]),
        CommitResult.VersionedObjectNotFound => new OpenEhrProblem.NotFound("A versioned object the contribution changes does not exist in the EHR."),
        CommitResult.VersionedObjectAlreadyExists => new OpenEhrProblem.AlreadyExists("A versioned object the contribution creates already exists."),
        CommitResult.EhrNotFound missing => new OpenEhrProblem.EhrNotFound(missing.EhrId),
        CommitResult.EhrNotModifiable locked => new OpenEhrProblem.NotModifiable(locked.EhrId),
        CommitResult.DirectoryAlreadyExists => new OpenEhrProblem.AlreadyExists(DirectoryAlreadyExistsMessage),
        CommitResult.EhrAlreadyExists => new OpenEhrProblem.AlreadyExists("The EHR id is already used in the tenant."),
        // The subject identifies a patient, so the message does not name it.
        CommitResult.SubjectAlreadyLinked => new OpenEhrProblem.AlreadyExists("The EHR_STATUS subject already has an EHR."),
        CommitResult.KindMismatch => new OpenEhrProblem.Invalid(
            ["A version changes a versioned object of another kind than its content."]),
        CommitResult.ReceiptAlreadyCommitted receipt => throw new InvalidOperationException(
            $"The store reported ingestion receipt '{receipt.Key}' already committed, but no ingestion write was given."),
        CommitResult.ContributionAlreadyExists => new OpenEhrProblem.AlreadyExists(ContributionUidInUse),
        CommitResult.TemplateChanged => new OpenEhrProblem.AlreadyExists(TemplateChangedMessage),
        CommitResult.SourcePurged => new OpenEhrProblem.AlreadyExists(SourcePurgedMessage),
        _ => throw new InvalidOperationException($"Unhandled commit result '{result.GetType().Name}'."),
    };

    // A stored deletion found by the store's atomic repeat of the checks: named by the kind of the version that met it.
    private async Task<OpenEhrResult<ContributionRecord>> CommitAsync(
        TenantId tenantId, ContributionWrite contribution, CancellationToken cancellationToken)
    {
        CommitResult result = await _unitOfWork.CommitAsync(tenantId, contribution, null, cancellationToken);
        return result is CommitResult.AlreadyDeleted deleted
            ? new OpenEhrProblem.Invalid(
                [AlreadyDeleted(contribution.Versions.First(v => v.VersionedObjectUid == deleted.VersionedObjectUid).Kind)])
            : Map(result);
    }

    private static string AlreadyDeleted(VersionedObjectKind kind) => $"The {VersionedObjectReader.Describe(kind)} is already deleted.";

    private async Task<bool> IsModifiableAsync(TenantId tenantId, EhrRecord ehr, CancellationToken cancellationToken)
    {
        VersionRecord status = await _reader.GetLatestStatusAsync(tenantId, ehr, cancellationToken);
        return ((EhrStatus)status.Data!).IsModifiable;
    }

    private VersionWrite NewVersion(VersionPlan plan, Stamp stamp) =>
        new(
            plan.Kind,
            plan.NewObjectUid,
            VersionOperation.Create,
            plan.VersionUid(stamp.SystemId) ?? throw new InvalidOperationException("A create always has a version uid."),
            null,
            ToAuditDetails(plan.Audit.Audit, stamp),
            plan.Audit.LifecycleState,
            stamp.Time,
            plan.Data);

    // The preceding version is compared here as well as by the store: the new uid and commit time are built from the
    // latest version read here, so a write must only be built when the caller's preceding version is that latest one. A
    // concurrent commit after this read makes the caller's preceding version stale, which the store reports as a typed
    // conflict; so the latest returned here is still the latest when the write applies. Returned with the plan as it is
    // committed: a contribution delete without content (VersionKindSource.Preceding) deletes the directory when its
    // preceding version is the directory's, and keeps its implied COMPOSITION otherwise (so an EHR_STATUS is a kind
    // mismatch, as before), the store's atomic kind check still applying to the resolved kind.
    private async Task<OpenEhrResult<(VersionPlan Plan, VersionRecord Latest)>> GetPrecedingAsync(
        TenantId tenantId, EhrRecord ehr, VersionPlan plan, CancellationToken cancellationToken)
    {
        Guid target = plan.TargetUid ?? ehr.EhrStatusUid;
        VersionRecord? latest = await _versionedObjects.GetLatestVersionAsync(tenantId, ehr.EhrId, target, cancellationToken);
        if (latest is { Kind: VersionedObjectKind.Folder } && plan.KindSource == VersionKindSource.Preceding)
        {
            // Only reachable through a storage without the directory capability (as the handler's check judges it) that
            // holds a directory: the handler could not see this FOLDER version, since its content did not name it.
            if (!_directorySupported)
            {
                return new OpenEhrProblem.NotSupported(DirectoryCapability.NotSupported);
            }

            plan = plan with { Kind = VersionedObjectKind.Folder, KindSource = VersionKindSource.Content };
        }

        string kind = VersionedObjectReader.Describe(plan.Kind);
        if (latest is null || (latest.Kind != plan.Kind && plan.KindSource == VersionKindSource.Route))
        {
            return new OpenEhrProblem.NotFound($"The EHR has no {kind} with this uid.");
        }

        if (latest.Kind != plan.Kind)
        {
            return new OpenEhrProblem.Invalid(
                [$"The version's content and its preceding version are of different kinds ({kind}, {VersionedObjectReader.Describe(latest.Kind)})."]);
        }

        // Plans whose target is known up front check the content uid when they are made (the EHR_STATUS route reads its
        // EHR's status for that). Only an EHR_STATUS route plan made while the EHR did not exist yet names no target: its
        // content uid is checked here against the status of the EHR created since, before the preceding version.
        if (plan.TargetUid is null && plan.Data is { } data && VersionPlan.CheckDeclaredUid(data, target) is { } uidError)
        {
            return new OpenEhrProblem.Invalid([uidError]);
        }

        // ITS-REST: a delete whose preceding version is not the latest is a conflict (409) even when the latest is
        // already a deletion; only a delete of the latest version that is itself a deletion is "already deleted" (400).
        // The store makes the same two checks in the same order (NotLatest, then AlreadyDeleted), atomically.
        // The planned preceding version is canonical (see CanonicalVersionUid), so the ordinal comparison, the same one
        // the store makes, ignores how the client spelled the object id (its case, or the hyphenless N form).
        if (!string.Equals(plan.PrecedingVersionUid!.Value, latest.Uid.Value, StringComparison.Ordinal))
        {
            return plan.Operation == VersionOperation.Delete
                ? new OpenEhrProblem.NotLatest(latest.Uid, StaleMessage)
                : new OpenEhrProblem.VersionConflict(latest.Uid, StaleMessage);
        }

        if (plan.Operation == VersionOperation.Delete && latest.IsDeleted)
        {
            return new OpenEhrProblem.Invalid([AlreadyDeleted(plan.Kind)]);
        }

        // The preceding version is the latest, and the last trunk version an OBJECT_VERSION_ID can number: no version can
        // follow it (see VersionPlan.VersionUid).
        if (latest.Uid.TrunkVersion == int.MaxValue)
        {
            return new OpenEhrProblem.Invalid([LastVersionMessage]);
        }

        // Checked last, so the update is known to follow the latest version, which is the one it is compared with: a
        // stale update is the conflict it is, not a refusal of its content against a version it does not follow. The
        // store's atomic check that the preceding version is still the latest keeps the comparison valid at the commit.
        if (plan.Data is Composition next
            && await GetComparedCompositionAsync(tenantId, ehr.EhrId, latest, cancellationToken) is { } compared
            && VersionedCompositionRules.Check(next, compared) is { Count: > 0 } broken)
        {
            return new OpenEhrProblem.Unprocessable(broken);
        }

        return (plan, latest);
    }

    // The composition an update's COMPOSITION is compared with (VersionedCompositionRules): the latest version's, already
    // read; for a restore, whose latest version is a deletion, the composition that deletion deleted, the one read more and
    // only then: the version the deletion names as its predecessor, and when the store holds no version under that exact
    // uid (data whose preceding uid is not spelled as the stored one) the newest version of the object that has data, from
    // the version listing, so such a restore is compared as well. Null only when the object holds no version with data: a
    // composition purged after its latest version was read (the store then refuses the commit as it finds it), so nothing
    // is refused for want of it.
    private async Task<Composition?> GetComparedCompositionAsync(
        TenantId tenantId, Guid ehrId, VersionRecord latest, CancellationToken cancellationToken)
    {
        if (latest.Data is Composition composition)
        {
            return composition;
        }

        if (latest.PrecedingVersionUid is { } deleted
            && await _versionedObjects.GetVersionAsync(tenantId, ehrId, deleted, cancellationToken) is { Data: Composition predecessor })
        {
            return predecessor;
        }

        IReadOnlyList<VersionRecord> versions =
            await _versionedObjects.GetVersionsAsync(tenantId, ehrId, latest.VersionedObjectUid, cancellationToken);
        return versions.LastOrDefault(v => v.Data is Composition)?.Data as Composition;
    }

    // The uid is the plan's (VersionPlan.VersionUid), the one the template check validated the content with: the preceding
    // version was just found to be the latest, so it is latest's object and version + 1, and found not to be the last
    // version number, so there is one.
    private VersionWrite NextVersion(VersionPlan plan, VersionRecord latest, Stamp stamp) =>
        new(
            plan.Kind,
            latest.VersionedObjectUid,
            plan.Operation,
            plan.VersionUid(stamp.SystemId)
                ?? throw new InvalidOperationException("A version is planned after the last version number; GetPrecedingAsync rejects that."),
            plan.PrecedingVersionUid,
            ToAuditDetails(plan.Audit.Audit, stamp),
            plan.Audit.LifecycleState,
            stamp.Time,
            plan.Data);

    private AuditDetails ToAuditDetails(ResolvedAudit audit, Stamp stamp) =>
        audit.ToAuditDetails(stamp.SystemId, stamp.Time, _defaultCommitterName);

    // One time for the whole contribution: the clock cut to whole milliseconds (the precision of the audit's
    // time_committed, so the recorded TimeCommitted and the rendered audit name the same instant and a version_at_time
    // read with the rendered time finds the version), but never earlier than a millisecond after strictlyAfter: for a
    // write to an existing EHR, the later of the EHR's creation and the latest of
    // the versions the contribution follows. So each new version is strictly after its predecessor, and every version
    // (a first composition version included) strictly after its EHR was created, even when the clock repeats a reading or
    // goes backwards; an at-time read before the EHR existed finds nothing. The store verifies every preceding version,
    // so that bound still holds when the contribution applies; an EHR's creation time never changes.
    private Stamp NewStamp(string systemId, DateTimeOffset? strictlyAfter = null)
    {
        DateTimeOffset time = WholeMilliseconds(_timeProvider.GetUtcNow());
        if (strictlyAfter is { } bound && time <= bound)
        {
            time = WholeMilliseconds(bound).AddMilliseconds(1);
        }

        return new Stamp(systemId, time);
    }

    private static DateTimeOffset WholeMilliseconds(DateTimeOffset time) =>
        time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMillisecond));

    private sealed record Stamp(string SystemId, DateTimeOffset Time);
}