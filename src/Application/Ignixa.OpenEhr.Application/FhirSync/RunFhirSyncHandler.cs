// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Handles <see cref="RunFhirSyncCommand"/>: one run of the FHIR sync job (ADR 2612 §10) for one tenant, reading one
/// window of its FHIR source's system history and committing it through the same committer as <c>$commit</c>
/// (<see cref="FhirSourceCommitter"/>).
/// </summary>
/// <remarks>
/// <para>
/// Refusals, each a problem with a fixed message, checked before anything is read from the store or the source, in this
/// order: a store whose unit of work does not declare <see cref="IEnforcesCommitPreconditions"/> or whose ingestion store
/// does not implement both <see cref="IIngestionCheckpointStore"/> and <see cref="IIngestionReceiptQuery"/> (the SQL
/// Server store until p24b) is <see cref="OpenEhrProblem.NotSupported"/>: without the receipt query the failed (poison)
/// receipts a run leaves behind could not be listed for an operator (<see cref="ListFailedFhirReceiptsQuery"/>); so is a
/// tenant without an enabled sync configuration, and one without a
/// FHIR Connect engine (<c>$commit</c>'s message); a sync <see cref="FhirSyncTenant.TemplateId"/> the tenant's engine
/// does not map to is <see cref="OpenEhrProblem.Invalid"/> (<c>$commit</c>'s message).
/// </para>
/// <para>
/// The run. The window is planned from the checkpoint of the tenant's source base URL
/// (<see cref="IIngestionStore.GetCheckpointAsync"/>, the endpoint every receipt of the source names) or the tenant's
/// initial start (<see cref="FhirSyncWindow.Plan"/>); an empty window reads nothing. <see cref="FhirHistoryWalker"/>
/// reads every page of it, and its entries are handled oldest first. A window with more pages than
/// <see cref="FhirSyncTenant.MaxPagesPerRun"/> or more bytes than <see cref="FhirSyncTenant.MaxWindowBytes"/> is not
/// given up: its span after the checkpoint (after its start when there is none) is halved, down to
/// <see cref="FhirSyncWindow.MinimumSpan"/>, and walked again until it fits (<see cref="FhirSyncWindow.TryShrink"/>), and
/// the run goes on with that window, so a backlog larger than one run is caught up over successive runs, each moving the
/// checkpoint to the end of the window it completed. The start is never moved, so the overlap is always read again: the
/// overlap and the minimum span together must fit the bounds, else the run fails with <see cref="WindowTooDense"/> and the
/// operator raises <see cref="FhirSyncTenant.MaxPagesPerRun"/>, <see cref="FhirSyncTenant.PageSize"/> or
/// <see cref="FhirSyncTenant.MaxWindowBytes"/>. Every walk counts: a run makes at most
/// <c>1 + ceil(log2((End - floor) / MinimumSpan))</c> walks (37 over the whole range of <see cref="DateTimeOffset"/>), each
/// of at most <see cref="FhirSyncTenant.MaxPagesPerRun"/> pages, all within <see cref="FhirSyncTenant.RunTimeout"/>.
/// An entry whose receipt is committed is
/// <see cref="FhirSyncItemOutcome.Replayed"/> and one whose receipt failed for good in an earlier run is
/// <see cref="FhirSyncItemOutcome.Skipped"/>, neither attempted again. A create or update is converted on its own first
/// (a probe). When the probe is admitted, maps nothing (a composition without content) and reports no
/// <c>unresolved-reference</c> issue, hydration could not change that (a resource of a type or code the mappings do not
/// cover), so it is <see cref="FhirSyncItemOutcome.Skipped"/> with nothing read or recorded. When the engine names a
/// Patient of the tenant's source as its subject, the Patient is read from the source (<c>{base}/Patient/{id}</c>) and
/// the collection Bundle of the resource and the Patient (<see cref="FhirHydrationBundle"/>) is converted, with the
/// entry's identity as the receipt (checked against the probe's root); otherwise the probe is the conversion. A hydrated
/// conversion that is admitted but maps nothing is <see cref="FhirSyncItemOutcome.Skipped"/> with nothing recorded, so
/// no empty composition is ever committed; a probe that maps nothing with an unresolved reference but no Patient of the
/// source to read (another server's Patient, or a subject of another type) cannot be decided, so the entry fails with
/// <see cref="UnreadSubjectError"/>. Any other conversion is committed, and the committer's outcome
/// counts as committed, updated or replayed. A deletion is skipped in <see cref="FhirSyncDeleteMode.Ignore"/> mode, and
/// in <see cref="FhirSyncDeleteMode.Delete"/> mode applied to the associated composition
/// (<see cref="FhirSourceCommitter.DeleteAsync"/>; skipped when there is none, failed with
/// <see cref="PatientRelinkedError"/> when the composition's EHR is no longer its Patient's, and with
/// <see cref="DeletionOvertakenError"/> when a retry finds a newer composition version than the one the deletion was
/// planned against). Either refusal stands: it is on the receipt, so every later attempt (in any later run) repeats it
/// with the same text and without planning or writing, until the deletion is superseded (below) or its receipt fails for
/// good, never re-planned against whatever Patient or version the store holds by then; a later attempt that fails for
/// another reason (a stored version it cannot be ordered against, contention, a fullUrl that is not the source's)
/// records the refusal's text again rather than its own, so the refusal is never erased.
/// </para>
/// <para>
/// Order. A resource's versions are applied in the order they were made, assuming one run per tenant at a time (the
/// host's duty; across runners there is no such guarantee). The committer orders every create, update and deletion it
/// plans against what the associated composition stores (<see cref="FhirSourceCommitter"/>'s remarks): a version whose
/// stored source version is not older, a newer version <c>$commit</c> or an earlier run committed whether or not the walk
/// holds it, is <see cref="FhirSyncItemOutcome.Skipped"/> as superseded with nothing written or recorded; one that cannot
/// be ordered against it fails with <see cref="UnorderedError"/>, and one whose stored composition names no readable source
/// version fails with <see cref="NoSourceVersionError"/>. The write names the composition version it read as its
/// preceding version, so a <c>$commit</c> landing after the read refuses it atomically and the replan orders again.
/// Sync commits record the entry's instant in the <c>FEEDER_AUDIT</c> for that comparison, and sync deletions record the
/// deletion's source version in the deleted version's commit audit, so a version older than a deletion the job applied is
/// superseded by it even when the walk does not hold the deletion (a retry whose window was shrunk to end before it).
/// Before any work, a version without a committed receipt is also skipped as superseded when a newer version of the same
/// resource in the walk has a committed receipt (<see cref="FhirWalkVersions"/>, which reads each resource's receipts
/// once per run, so the run's store reads stay linear in its entries): a version that became visible late, or a deletion
/// skipped for want of an association before a newer version created one, read again in the overlap with a newer
/// deletion or version, never overwrites or deletes it. A version of a resource one of whose older versions failed in this run and is
/// still pending is <see cref="FhirSyncItemOutcome.Deferred"/>: nothing is written or recorded, and it holds the
/// checkpoint like that failure, so the next run reads both again and applies them in order. An older version that
/// failed for good (poison) defers nothing.
/// </para>
/// <para>
/// Failures. An entry that fails (not admitted, refused by the committer, a Patient the source does not have, a Patient
/// read that is not that Patient, content that depends on a subject the job does not read, a <c>fullUrl</c> that is not
/// the source's URL of its resource, <see cref="ForeignFullUrlError"/>) is recorded with <see cref="IIngestionStore.RecordFailureAsync"/> with a fixed sentence
/// chosen by the kind of failure (never a problem's or the engine's text) and the tenant's
/// <see cref="FhirSyncTenant.MaxAttempts"/>; it does not stop the run. An entry with a foreign <c>fullUrl</c> fails
/// before anything else is decided for it: never replayed, skipped (in <see cref="FhirSyncDeleteMode.Ignore"/> mode too) or
/// deferred, deferring no newer version, and counted <see cref="FhirSyncItemOutcome.Poison"/> when its key's receipt is
/// already committed or failed for good (nothing can be recorded then; in every run that reads it). When a valid entry of
/// the same walk names its key, that entry governs the receipt: the foreign one counts
/// <see cref="FhirSyncItemOutcome.Failed"/>, records nothing and does not hold the checkpoint, and the run view says so
/// with <see cref="ForeignFullUrlError"/> as its <see cref="FhirSyncRunView.ForeignEntryError"/>, whether or not the
/// checkpoint advanced (its <see cref="FhirSyncRunView.Reason"/> is unaffected). It counts <see cref="FhirSyncItemOutcome.Failed"/>
/// while its receipt stays <see cref="ReceiptState.Pending"/>, and <see cref="FhirSyncItemOutcome.Poison"/> on the attempt
/// that makes it <see cref="ReceiptState.Failed"/> (once per source version); when the store answers with a
/// <see cref="ReceiptState.Committed"/> receipt (<c>$commit</c> committed the same version meanwhile, and a committed
/// receipt is never failed) it counts <see cref="FhirSyncItemOutcome.Replayed"/>. While a failed entry's receipt is still
/// <see cref="ReceiptState.Pending"/> the checkpoint does not advance, so the next run reads the entry again; once the
/// receipt is <see cref="ReceiptState.Failed"/> (poison) it no longer holds the checkpoint back. The run itself stops
/// as <see cref="FhirSyncRunOutcome.Failed"/>, with the checkpoint unchanged and nothing recorded for the entry at hand,
/// when the walk stops (for a reason other than a window too large, or for <see cref="WindowTooDense"/>), a Patient read
/// fails for a reason other than 404 or 410 (the client's fixed reason), the run
/// exceeds <see cref="FhirSyncTenant.RunTimeout"/>, or the tenant's FHIR Connect configuration changed under it. Patient
/// reads need no budget of their own: an entry reads at most one Patient, and a completed walk holds at most
/// <c>MaxPagesPerRun × PageSize</c> entries. A failed run is
/// a view rather than a problem: no problem kind fits a source that misbehaves (there is no 502).
/// </para>
/// <para>
/// The checkpoint. A run that handled every entry with no failed entry still pending and no deferred entry advances the
/// checkpoint to the end of the window it walked to completion (shrunk or not: only the half-open window
/// <c>[Start, End)</c> actually read is ever passed) with
/// <see cref="IIngestionCheckpointStore.TryAdvanceCheckpointAsync"/>, expecting the checkpoint it
/// read at the start; when another run moved it meanwhile, or it is already at or past the window's end, it is not
/// advanced and the view says why. Any exception or cancellation of the caller propagates before that, leaving the
/// checkpoint where it was; receipts make the next run's re-read a no-op.
/// </para>
/// <para>
/// Every entry's outcome and the run's duration are recorded on <see cref="FhirSyncMetrics"/>. Holds no state between
/// runs; as thread-safe as its dependencies.
/// </para>
/// </remarks>
internal sealed class RunFhirSyncHandler : IRequestHandler<RunFhirSyncCommand, OpenEhrResult<FhirSyncRunView>>
{
    public const string NotEnabled = "The FHIR sync job is not configured or not enabled for this tenant.";
    public const string UnsafeStorage = "This server's storage cannot run the FHIR sync job safely.";
    public const string EmptyWindow = "The window holds no instant yet, so nothing was read.";
    public const string PendingFailures = "An entry of the window failed and will be retried, so the checkpoint stays for the next run.";
    public const string CheckpointMoved = "Another run moved the checkpoint after this run read it.";
    public const string CheckpointNotBefore = "The checkpoint is already at or after the window's end.";
    public const string RunTimedOut = "The run took longer than its RunTimeout.";
    public const string ConfigurationChanged = "The tenant's FHIR Connect configuration changed during the run.";
    public const string WindowTooDense =
        "The history after the checkpoint does not fit one run's bounds even in the shortest window a run reads; raise MaxPagesPerRun, PageSize or MaxWindowBytes.";

    public const string NotAdmittedError = "The FHIR resource version was not admitted or could not be converted.";
    public const string IdentityMismatchError = "The FHIR resource's identity is not the one its history entry names.";
    public const string PatientMissingError = "The FHIR source has no Patient the resource names (404 or 410).";
    public const string NotThePatientError = "The FHIR source's answer to the Patient read is not that Patient.";
    public const string RefusedError = "The FHIR resource version was refused: not admitted, no Patient of this source, or not conformant to the template.";
    public const string ContendedError = "Concurrent commits of the FHIR resource or its Patient kept conflicting with the sync job.";
    public const string NotModifiableError = "The Patient's EHR is not modifiable.";
    public const string NotCommittedError = "The FHIR resource version could not be committed.";
    public const string PatientRelinkedError = "The deleted FHIR resource's EHR is no longer linked to the Patient its composition was committed for.";
    public const string DeletionOvertakenError = "The deleted FHIR resource's composition got a newer version after the deletion was planned.";
    public const string UnreadSubjectError = "The FHIR resource's content depends on a subject the sync job does not read from its source.";
    public const string ForeignFullUrlError = "The history entry's fullUrl is not the FHIR source's URL of its resource.";
    public const string UnorderedError = FhirSourceCommitter.UnorderedSourceVersion;
    public const string NoSourceVersionError = FhirSourceCommitter.NoStoredSourceVersion;

    private const string PatientType = "Patient";

    private readonly FhirSyncSettings _settings;
    private readonly IFhirSourceClient _client;
    private readonly FhirSourceCommitter _committer;
    private readonly FhirConnectEngineRegistry _engines;
    private readonly IIngestionStore _ingestion;
    private readonly IIngestionCheckpointStore? _checkpoints;
    private readonly TimeProvider _timeProvider;
    private readonly FhirSyncMetrics _metrics;
    private readonly FhirHistoryWalker _walker;

    public RunFhirSyncHandler(
        FhirSyncSettings settings,
        IFhirSourceClient client,
        FhirSourceCommitter committer,
        FhirConnectEngineRegistry engines,
        IIngestionStore ingestion,
        TimeProvider timeProvider,
        FhirSyncMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(committer);
        ArgumentNullException.ThrowIfNull(engines);
        ArgumentNullException.ThrowIfNull(ingestion);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(metrics);
        _settings = settings;
        _client = client;
        _committer = committer;
        _engines = engines;
        _ingestion = ingestion;
        _checkpoints = ingestion as IIngestionCheckpointStore;
        _timeProvider = timeProvider;
        _metrics = metrics;
        _walker = new FhirHistoryWalker(client);
    }

    /// <inheritdoc />
    public async Task<OpenEhrResult<FhirSyncRunView>> HandleAsync(RunFhirSyncCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Refusal(request.TenantId, out FhirSyncTenant? tenant) is { } refusal)
        {
            return refusal;
        }

        long started = _timeProvider.GetTimestamp();
        var run = new Run(tenant!, _metrics);
        try
        {
            using var timeout = new CancellationTokenSource(tenant!.RunTimeout, _timeProvider);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                return await RunAsync(run, _checkpoints!, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                // The run's own deadline, not the caller's cancellation: an expected end of a run, reported as a failed run.
                return run.Failed(RunTimedOut);
            }
        }
        finally
        {
            _metrics.RecordRun(request.TenantId, _timeProvider.GetElapsedTime(started));
        }
    }

    private static bool IsRefusal(FhirConnectIssue issue) =>
        issue.Severity is FhirConnectIssueSeverity.Fatal or FhirConnectIssueSeverity.Error;

    private static bool IsUnresolvedReference(FhirConnectIssue issue) =>
        string.Equals(issue.Code, FhirConnectIssueCodes.UnresolvedReference, StringComparison.Ordinal);

    // An admitted conversion without a refusal whose composition has no content: the template maps nothing of the source.
    private static bool IsEmpty(FhirConnectResult<Composition> result) =>
        result.SourceAdmitted && !result.Issues.Any(IsRefusal) && result.Value is { Content: null or [] };

    // The probe's root, when the engine admitted the source, must be the history entry's resource; a root without a version
    // id (a resource whose version the walker took from the etag) takes the entry's.
    private static bool IsEntry(FhirSourceRoot root, FhirHistoryEntry entry) =>
        root.ResourceType == entry.ResourceType
        && root.LogicalId == entry.LogicalId
        && (root.VersionId is null || root.VersionId == entry.VersionId);

    private static Step ProblemStep(OpenEhrProblem problem) => problem switch
    {
        // The refusals were checked before the run; met now, the tenant's engine or template changed under it.
        OpenEhrProblem.NotSupported or OpenEhrProblem.Invalid => Step.Stop(ConfigurationChanged),

        // The committer's ordering refusals (FhirSourceCommitter's remarks), each with its fixed text.
        OpenEhrProblem.VersionConflict { Message: UnorderedError } => Step.Fail(UnorderedError),
        OpenEhrProblem.VersionConflict { Message: NoSourceVersionError } => Step.Fail(NoSourceVersionError),
        OpenEhrProblem.Unprocessable => Step.Fail(RefusedError),
        OpenEhrProblem.AlreadyExists => Step.Fail(ContendedError),
        OpenEhrProblem.NotModifiable => Step.Fail(NotModifiableError),
        _ => Step.Fail(NotCommittedError),
    };

    private OpenEhrProblem? Refusal(TenantId tenantId, out FhirSyncTenant? tenant)
    {
        tenant = null;
        if (!_committer.StorageEnforcesPreconditions || _checkpoints is null || _ingestion is not IIngestionReceiptQuery)
        {
            return new OpenEhrProblem.NotSupported(UnsafeStorage);
        }

        if (!_settings.TryGetTenant(tenantId, out tenant) || !tenant.Enabled)
        {
            return new OpenEhrProblem.NotSupported(NotEnabled);
        }

        if (!_engines.TryGet(tenantId, out FhirConnectTenantEngine? engine))
        {
            return new OpenEhrProblem.NotSupported(FhirSourceConverter.NotConfigured);
        }

        return engine.TemplateIds.Contains(tenant.TemplateId) ? null : new OpenEhrProblem.Invalid([FhirSourceConverter.UnknownTemplate]);
    }

    private async Task<FhirSyncRunView> RunAsync(Run run, IIngestionCheckpointStore checkpoints, CancellationToken cancellationToken)
    {
        FhirSyncTenant tenant = run.Tenant;
        string endpoint = tenant.Source.SourceBaseUrl;
        DateTimeOffset? checkpoint = await _ingestion.GetCheckpointAsync(tenant.TenantId, endpoint, cancellationToken).ConfigureAwait(false);
        run.Window = FhirSyncWindow.Plan(tenant, checkpoint, _timeProvider);
        if (run.Window.IsEmpty)
        {
            return run.Completed(advanced: false, EmptyWindow);
        }

        FhirHistoryWalk walk = await WalkWithinBoundsAsync(run, checkpoint ?? run.Window.Start, cancellationToken).ConfigureAwait(false);
        if (walk is FhirHistoryWalk.Stopped stopped)
        {
            return run.Failed(stopped.Reason);
        }

        var completed = (FhirHistoryWalk.Completed)walk;
        foreach (string _ in completed.Skipped)
        {
            run.Count(FhirSyncItemOutcome.Skipped);
        }

        IReadOnlyList<FhirHistoryEntry> entries = completed.Entries;
        SourceVersionKey?[] keys = [.. entries.Select(entry => entry.HasForeignFullUrl ? null : KeyOf(tenant, entry))];
        var versions = new FhirWalkVersions(_ingestion, tenant.TenantId, keys);

        // The keys the walk's own entries (not foreign) name: each governs its receipt, which a foreign entry claiming the
        // same key never records on.
        HashSet<SourceVersionKey> ownKeys = [.. keys.OfType<SourceVersionKey>()];
        for (int i = 0; i < entries.Count; i++)
        {
            if (await HandleEntryAsync(run, entries[i], versions, ownKeys, i, cancellationToken).ConfigureAwait(false) is { } stop)
            {
                return run.Failed(stop);
            }
        }

        if (run.HasPendingFailure)
        {
            return run.Completed(advanced: false, PendingFailures);
        }

        if (checkpoint is { } reached && run.Window.End <= reached)
        {
            return run.Completed(advanced: false, CheckpointNotBefore);
        }

        bool advanced = await checkpoints
            .TryAdvanceCheckpointAsync(tenant.TenantId, endpoint, checkpoint, run.Window.End, cancellationToken)
            .ConfigureAwait(false);
        return run.Completed(advanced, advanced ? null : CheckpointMoved);
    }

    private static SourceVersionKey KeyOf(FhirSyncTenant tenant, FhirHistoryEntry entry) =>
        new(new SourceResourceKey(tenant.Source.SourceBaseUrl, entry.ResourceType, entry.LogicalId), entry.VersionId);

    // The refusal of a deletion (for a relink, or for being overtaken) an earlier attempt recorded on the receipt, which
    // stands until the deletion is superseded or the receipt fails for good; null when there is none.
    private static string? StandingRefusal(SourceReceipt? receipt) =>
        receipt is { State: ReceiptState.Pending, LastError: PatientRelinkedError or DeletionOvertakenError } ? receipt.LastError : null;

    // Walks run.Window; while the walk stops only because the window has more pages or bytes than one run reads, halves
    // the window's span after floor (the checkpoint, else the window's start) and walks again (FhirSyncWindow.TryShrink),
    // so a backlog larger than one run is caught up over successive runs, each moving the checkpoint to the end of the
    // window it completed. Every walk's pages count toward run.PagesRead. A window at the minimum span that still does not
    // fit stops the run with WindowTooDense.
    private async Task<FhirHistoryWalk> WalkWithinBoundsAsync(Run run, DateTimeOffset floor, CancellationToken cancellationToken)
    {
        while (true)
        {
            FhirHistoryWalk walk = await _walker.WalkAsync(run.Tenant, run.Window, cancellationToken).ConfigureAwait(false);
            run.PagesRead += walk switch
            {
                FhirHistoryWalk.Completed completed => completed.PagesRead,
                FhirHistoryWalk.Stopped stopped => stopped.PagesRead,
                _ => throw new InvalidOperationException($"The history walker returned an unknown outcome: {walk.GetType().Name}."),
            };
            if (walk is not FhirHistoryWalk.Stopped { Reason: FhirHistoryWalker.TooManyPages or FhirHistoryWalker.TooManyBytes } overflowed)
            {
                return walk;
            }

            if (!run.Window.TryShrink(floor, out FhirSyncWindow? shrunk))
            {
                return overflowed with { Reason = WindowTooDense };
            }

            run.Window = shrunk;
        }
    }

    // Handles one entry, the walk's entry number index; returns why the run stops, or null to go on. versions answers
    // whether a newer version of the entry's resource in the walk is committed (FhirWalkVersions); ownKeys are the keys
    // the walk's entries that are not foreign name.
    private async Task<string?> HandleEntryAsync(
        Run run, FhirHistoryEntry entry, FhirWalkVersions versions, HashSet<SourceVersionKey> ownKeys, int index, CancellationToken cancellationToken)
    {
        FhirSyncTenant tenant = run.Tenant;
        SourceVersionKey key = KeyOf(tenant, entry);
        if (entry.HasForeignFullUrl)
        {
            await FailForeignAsync(run, key, ownKeys.Contains(key), cancellationToken).ConfigureAwait(false);
            return null;
        }

        if (entry.Operation == FhirHistoryOperation.Delete && tenant.DeleteMode == FhirSyncDeleteMode.Ignore)
        {
            run.Count(FhirSyncItemOutcome.Skipped);
            return null;
        }

        SourceReceipt? receipt = await _ingestion.GetReceiptAsync(tenant.TenantId, key, cancellationToken).ConfigureAwait(false);
        if (receipt?.State is ReceiptState.Committed or ReceiptState.Failed)
        {
            // A receipt that failed for good was counted poison by the run that failed it; it is not a new poison now.
            run.Count(receipt.State == ReceiptState.Committed ? FhirSyncItemOutcome.Replayed : FhirSyncItemOutcome.Skipped);
            return null;
        }

        // Versions apply in the order they were made: an older version is never applied over a newer one, and a newer one
        // waits while an older one is still to be retried. A newer version of the walk with a committed receipt skips this
        // one here, before any work; the committer orders every attempt it plans against the stored composition's source
        // version (a deletion's own, when the job deleted it).
        if (await versions.IsSupersededAsync(index, cancellationToken).ConfigureAwait(false))
        {
            run.Count(FhirSyncItemOutcome.Skipped);
            return null;
        }

        if (run.PendingResources.Contains(key.Resource))
        {
            run.Count(FhirSyncItemOutcome.Deferred);
            run.HasPendingFailure = true;
            return null;
        }

        string? standing = StandingRefusal(receipt);
        Step step = entry.Operation switch
        {
            // A refusal for a relink or for being overtaken, recorded on the receipt by an earlier attempt, stands in every
            // later run (crash-safe, since it is on the receipt): the committer answers the deletion again without
            // planning it unless a newer version supersedes it.
            FhirHistoryOperation.Delete => await DeleteAsync(tenant, key, entry.LastUpdated, standing, cancellationToken).ConfigureAwait(false),
            _ => await UpsertAsync(run, entry, cancellationToken).ConfigureAwait(false),
        };
        if (step.StopReason is { } stop)
        {
            return stop;
        }

        if (step.Error is { } error)
        {
            // A standing refusal is never replaced: whatever this attempt failed for (a stored version it cannot be ordered
            // against, contention, anything but a supersession, which is not a failure), the receipt keeps the refusal's
            // text, so the next attempt refuses again instead of planning afresh against whatever the store holds then.
            SourceReceipt failed = await _ingestion
                .RecordFailureAsync(tenant.TenantId, key, standing ?? error, tenant.MaxAttempts, cancellationToken)
                .ConfigureAwait(false);

            // The receipt was neither committed nor failed when read above: Failed now is this attempt's doing (poison, once
            // per source version), and Committed means another writer ($commit) committed this very version meanwhile, which
            // the store keeps, so the entry is replayed rather than failed.
            FhirSyncItemOutcome outcome = failed.State switch
            {
                ReceiptState.Pending => FhirSyncItemOutcome.Failed,
                ReceiptState.Failed => FhirSyncItemOutcome.Poison,
                ReceiptState.Committed => FhirSyncItemOutcome.Replayed,
                var other => throw new InvalidOperationException($"The ingestion store returned an unknown receipt state: {other}."),
            };
            run.Count(outcome);
            if (outcome == FhirSyncItemOutcome.Failed)
            {
                run.HasPendingFailure = true;
                run.PendingResources.Add(key.Resource);
            }

            return null;
        }

        run.Count(step.Outcome);
        return null;
    }

    // An entry whose fullUrl names another server's resource (or another resource) fails as an item, not the walk: the
    // rest of the window is the source's own and is still applied. The walker reads the fullUrl (it alone parses the
    // page); the run fails the entry before anything else is decided for it, since its key names a version of this
    // source the entry may not be: no receipt of that key makes it replayed or skipped, Ignore mode does not skip it, no
    // older failure defers it, and its failure defers no newer version of the resource (nor does it supersede one, see
    // FhirWalkVersions). The failure is on the receipt (pending, then poison after MaxAttempts) where an operator finds
    // it, holding the checkpoint until then, rather than being skipped past it unseen. When the key's receipt is already
    // committed or failed for good nothing can be recorded (the store keeps a committed receipt, and one failed for good
    // keeps the reason it failed with), so the entry fails for good: poison, holding nothing, in every run that reads it.
    // When the key is also a valid entry's in the same walk (governed), that entry governs the receipt: the foreign one
    // counts failed and records nothing, so it can neither spend the receipt's last attempt (failing it for good, which
    // would make the valid entry skipped) nor hold the checkpoint; the run view's ForeignEntryError says so.
    private async Task FailForeignAsync(Run run, SourceVersionKey key, bool governed, CancellationToken cancellationToken)
    {
        if (governed)
        {
            run.Count(FhirSyncItemOutcome.Failed);
            run.HasUnrecordedForeignFailure = true;
            return;
        }

        FhirSyncTenant tenant = run.Tenant;
        SourceReceipt? receipt = await _ingestion.GetReceiptAsync(tenant.TenantId, key, cancellationToken).ConfigureAwait(false);
        if (receipt?.State is ReceiptState.Committed or ReceiptState.Failed)
        {
            run.Count(FhirSyncItemOutcome.Poison);
            return;
        }

        // A standing refusal of the key's deletion is kept, as for every failure.
        SourceReceipt failed = await _ingestion
            .RecordFailureAsync(tenant.TenantId, key, StandingRefusal(receipt) ?? ForeignFullUrlError, tenant.MaxAttempts, cancellationToken)
            .ConfigureAwait(false);

        // Failed now is this attempt's doing; Committed means another writer committed the key's version meanwhile, which
        // the store keeps: either way nothing more can be recorded for the entry.
        FhirSyncItemOutcome outcome = failed.State switch
        {
            ReceiptState.Pending => FhirSyncItemOutcome.Failed,
            ReceiptState.Failed or ReceiptState.Committed => FhirSyncItemOutcome.Poison,
            var other => throw new InvalidOperationException($"The ingestion store returned an unknown receipt state: {other}."),
        };
        run.Count(outcome);
        run.HasPendingFailure |= outcome == FhirSyncItemOutcome.Failed;
    }

    // refusedBefore: the refusal an earlier attempt recorded on the receipt (one of the two deletion refusals), which stands.
    private async Task<Step> DeleteAsync(
        FhirSyncTenant tenant, SourceVersionKey key, DateTimeOffset lastUpdated, string? refusedBefore, CancellationToken cancellationToken)
    {
        OpenEhrResult<FhirSourceDeletion> deleted = await _committer
            .DeleteAsync(tenant.TenantId, key, lastUpdated, refusedBefore is not null, cancellationToken)
            .ConfigureAwait(false);
        if (!deleted.IsSuccess)
        {
            // The committer refuses a deletion as unprocessable for one reason alone: the composition's EHR is no longer
            // linked to the Patient it was committed for; and as not latest for one reason alone: on a retry, the
            // composition has a newer version than the one the deletion was planned against. On a retry it checks both
            // before refusing for the order, so a version that breaks the pin gets one of these standing texts.
            return deleted.Problem switch
            {
                OpenEhrProblem.Unprocessable => Step.Fail(PatientRelinkedError),
                OpenEhrProblem.NotLatest => Step.Fail(DeletionOvertakenError),
                var problem => ProblemStep(problem),
            };
        }

        return deleted.Value switch
        {
            FhirSourceDeletion.Deleted => Step.Done(FhirSyncItemOutcome.Deleted),
            FhirSourceDeletion.Replayed => Step.Done(FhirSyncItemOutcome.Replayed),
            FhirSourceDeletion.Refused => Step.Fail(refusedBefore ?? throw new InvalidOperationException("The committer refused a deletion it was not asked to refuse.")),
            _ => Step.Done(FhirSyncItemOutcome.Skipped),
        };
    }

    private async Task<Step> UpsertAsync(Run run, FhirHistoryEntry entry, CancellationToken cancellationToken)
    {
        FhirSyncTenant tenant = run.Tenant;
        OpenEhrResult<FhirConversion> probe = await _committer
            .ConvertAsync(tenant.TenantId, entry.Resource, FhirVersion.R4, tenant.TemplateId, cancellationToken)
            .ConfigureAwait(false);
        if (!probe.IsSuccess)
        {
            return ProblemStep(probe.Problem);
        }

        FhirConnectResult<Composition> result = probe.Value.Result;
        if (result.SourceRoot is { } root && !IsEntry(root, entry))
        {
            return Step.Fail(IdentityMismatchError);
        }

        // Unmapped for sure only when the probe maps nothing and no reference went unresolved: hydration then cannot add
        // anything, so no Patient is read.
        if (IsEmpty(result) && !result.Issues.Any(IsUnresolvedReference))
        {
            return Step.Done(FhirSyncItemOutcome.Skipped);
        }

        FhirConversion conversion = probe.Value;
        if (HydrationPatient(tenant, entry, result) is { } patientId)
        {
            var patientUri = new Uri($"{tenant.Source.SourceBaseUrl}/{PatientType}/{patientId}", UriKind.Absolute);
            FhirSourceRead read = await _client.GetAsync(tenant.TenantId, patientUri, cancellationToken).ConfigureAwait(false);
            byte[]? bundle;
            switch (read)
            {
                case FhirSourceRead.Succeeded succeeded:
                    bundle = FhirHydrationBundle.Create(tenant.Source.SourceBaseUrl, entry, patientId, succeeded.Body);
                    if (bundle is null)
                    {
                        return Step.Fail(NotThePatientError);
                    }

                    break;
                case FhirSourceRead.NotFound or FhirSourceRead.Gone:
                    return Step.Fail(PatientMissingError);
                case FhirSourceRead.Failed failed:
                    // The source or the network failed, not the entry: nothing is recorded against it.
                    return Step.Stop(failed.Reason);
                default:
                    throw new InvalidOperationException($"The FHIR source client returned an unknown outcome: {read.GetType().Name}.");
            }

            OpenEhrResult<FhirConversion> hydrated = await _committer
                .ConvertAsync(tenant.TenantId, bundle, FhirVersion.R4, tenant.TemplateId, cancellationToken)
                .ConfigureAwait(false);
            if (!hydrated.IsSuccess)
            {
                return ProblemStep(hydrated.Problem);
            }

            conversion = hydrated.Value;

            // Committing a conversion that maps nothing would file an empty composition in the Patient's EHR. This one ran
            // with the Patient, so nothing more can be resolved: the resource is unmapped.
            if (IsEmpty(conversion.Result))
            {
                return Step.Done(FhirSyncItemOutcome.Skipped);
            }
        }
        else if (IsEmpty(result))
        {
            // The probe maps nothing but a reference went unresolved, so hydration could give it content, yet the engine
            // names no Patient of this source to read: whether it is unmapped cannot be decided, so it fails (and holds the
            // checkpoint) rather than being skipped past it.
            return Step.Fail(UnreadSubjectError);
        }

        var identity = new FhirSourceRoot(entry.ResourceType, entry.LogicalId, entry.VersionId);
        OpenEhrResult<CommitFhirView>? committed = await _committer
            .CommitConversionAsync(tenant.TenantId, conversion, identity, entry.LastUpdated, cancellationToken)
            .ConfigureAwait(false);
        if (committed is null)
        {
            // The stored composition's source version is not older (a newer version $commit or an earlier run committed):
            // superseded, nothing written.
            return Step.Done(FhirSyncItemOutcome.Skipped);
        }

        if (!committed.IsSuccess)
        {
            return ProblemStep(committed.Problem);
        }

        return Step.Done(committed.Value.Outcome switch
        {
            CommitFhirOutcome.Created => FhirSyncItemOutcome.Committed,
            CommitFhirOutcome.Updated => FhirSyncItemOutcome.Updated,
            CommitFhirOutcome.Replayed => FhirSyncItemOutcome.Replayed,
            var other => throw new InvalidOperationException($"The committer returned an unknown outcome: {other}."),
        });
    }

    // The Patient the engine named as the subject, when it is a Patient of the tenant's source other than the resource
    // itself, with a FHIR id (so its URL is the source's); else null.
    private static string? HydrationPatient(FhirSyncTenant tenant, FhirHistoryEntry entry, FhirConnectResult<Composition> result) =>
        result.Subject is { ResourceType: PatientType } patient
        && (patient.AbsoluteBase is null || tenant.Source.IsSourceRestBase(patient.AbsoluteBase))
        && FhirSourceVersion.IsId(patient.LogicalId)
        && !(entry.ResourceType == PatientType && entry.LogicalId == patient.LogicalId)
            ? patient.LogicalId
            : null;

    private sealed class Run(FhirSyncTenant tenant, FhirSyncMetrics metrics)
    {
        private FhirSyncCounts _counts = FhirSyncCounts.None;

        public FhirSyncTenant Tenant { get; } = tenant;

        public FhirSyncWindow Window { get; set; } = new(tenant.InitialStart, tenant.InitialStart);

        public int PagesRead { get; set; }

        public bool HasPendingFailure { get; set; }

        // A foreign entry failed without being recorded, since a valid entry of the walk names its key.
        public bool HasUnrecordedForeignFailure { get; set; }

        // The resources one of whose versions failed in this run and will be retried: their newer versions are deferred.
        public HashSet<SourceResourceKey> PendingResources { get; } = [];

        public void Count(FhirSyncItemOutcome outcome)
        {
            _counts = _counts.Add(outcome);
            metrics.RecordItem(Tenant.TenantId, outcome);
        }

        public FhirSyncRunView Completed(bool advanced, string? reason) =>
            new(Tenant.TenantId, FhirSyncRunOutcome.Completed, Window, PagesRead, _counts, advanced, reason, ForeignEntryError);

        public FhirSyncRunView Failed(string reason) =>
            new(Tenant.TenantId, FhirSyncRunOutcome.Failed, Window, PagesRead, _counts, CheckpointAdvanced: false, reason, ForeignEntryError);

        private string? ForeignEntryError => HasUnrecordedForeignFailure ? ForeignFullUrlError : null;
    }

    /// <summary>What handling one entry came to: an outcome, a failure to record, or a reason to stop the run.</summary>
    private readonly record struct Step(FhirSyncItemOutcome Outcome, string? Error, string? StopReason)
    {
        public static Step Done(FhirSyncItemOutcome outcome) => new(outcome, null, null);

        public static Step Fail(string error) => new(FhirSyncItemOutcome.Failed, error, null);

        public static Step Stop(string reason) => new(FhirSyncItemOutcome.Failed, null, reason);
    }
}
