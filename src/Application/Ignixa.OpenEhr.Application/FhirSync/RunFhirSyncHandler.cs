// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Fhir.DataTypes;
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
/// order: a store whose unit of work does not declare <see cref="IEnforcesSubjectLinkIdentity"/> (one that compares the
/// subject key alone, declaring only <see cref="IEnforcesCommitPreconditions"/>, would let an EHR_STATUS change of the FHIR
/// Patient link's scheme or party type pass) or whose ingestion store
/// does not implement both <see cref="IIngestionCheckpointStore"/> and <see cref="IIngestionReceiptQuery"/> (the
/// in-memory and SQL Server stores do; the SQL Server receipt query needs schema v4, migration 0004) is <see cref="OpenEhrProblem.NotSupported"/>: without the receipt query the failed (poison)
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
/// <see cref="FhirSyncTenant.MaxPagesPerRun"/> or more bytes than <see cref="FhirSyncTenant.MaxWindowBytes"/>, or with a
/// page larger than <see cref="FhirSyncTenant.MaxResponseBytes"/> (the client's <see cref="FhirSourceRead.TooLarge"/>,
/// which the walker stops at with <see cref="FhirHistoryWalker.ResponseTooLarge"/>:
/// a window with fewer versions answers smaller pages), is not
/// given up: its span after the checkpoint (after its start when there is none) is halved, down to
/// <see cref="FhirSyncWindow.MinimumSpan"/>, and walked again until it fits (<see cref="FhirSyncWindow.TryShrink"/>), and
/// the run goes on with that window, so a backlog larger than one run is caught up over successive runs, each moving the
/// checkpoint to the end of the window it completed. The start is never moved, so the overlap is always read again: the
/// overlap and the minimum span together must fit the bounds, else the run fails with <see cref="WindowTooDense"/> and the
/// operator raises <see cref="FhirSyncTenant.MaxPagesPerRun"/>, <see cref="FhirSyncTenant.PageSize"/> or
/// <see cref="FhirSyncTenant.MaxWindowBytes"/>, or, when the last walk stopped at a page too large, with
/// <see cref="PageTooLarge"/> and the operator lowers <see cref="FhirSyncTenant.PageSize"/> or raises
/// <see cref="FhirSyncTenant.MaxResponseBytes"/>. Every walk counts: a run makes at most
/// <c>1 + ceil(log2((End - floor) / MinimumSpan))</c> walks (37 over the whole range of <see cref="DateTimeOffset"/>), each
/// of at most <see cref="FhirSyncTenant.MaxPagesPerRun"/> pages, all within <see cref="FhirSyncTenant.RunTimeout"/>.
/// An entry whose receipt is committed is
/// <see cref="FhirSyncItemOutcome.Replayed"/> and one whose receipt failed for good in an earlier run is
/// <see cref="FhirSyncItemOutcome.Skipped"/>, neither attempted again. A create or update is first ordered against the
/// stored composition (<see cref="FhirSourceCommitter.IsSupersededAsync"/>, the order below): one a stored version
/// supersedes is <see cref="FhirSyncItemOutcome.Skipped"/> before it is converted, before its Patient is read and before
/// any refusal that depends on its subject, nothing read or recorded. It is ordered again before an item failure is
/// recorded, so a version superseded meanwhile (for example, by a relink and a <c>$commit</c> during its Patient read) is
/// skipped rather than failed (replayed when the stored version is this very one). A Patient read's transport failure
/// always stops the run with the client's reason, without a supersession re-check. Otherwise it is converted on its own
/// first (a probe), which establishes its subject. When the engine names a
/// Patient of the tenant's source as its subject, the Patient is always read, whatever the probe maps (F215b: a mapping
/// can read the hydration Bundle's Patient entry directly, <c>entry.resource.ofType(Patient).name.family</c>, following no
/// reference, so a probe that maps nothing without an <c>unresolved-reference</c> issue does not show that the Patient
/// cannot add content; so every resource that names a readable Patient costs one Patient read, even an unmapped one), from the source (<c>{base}/Patient/{id}</c>, the
/// job's read policy, or <c>{base}/Patient/{id}/_history/{vid}</c> when every reference to it in the resource's own
/// top-level subject elements names that version, which the answer must then be; nested resources' references do not
/// affect the choice: <see cref="FhirHydrationBundle.SubjectVersion"/>) and
/// the collection Bundle of the resource and the Patient (<see cref="FhirHydrationBundle"/>) is converted, with the
/// entry's identity as the receipt (checked against the probe's root), and the entry is decided on that conversion.
/// Otherwise the probe is the conversion and decides: when it is admitted and maps nothing (a composition without
/// content), it is <see cref="FhirSyncItemOutcome.Skipped"/> with nothing read or recorded when it reports no loss of
/// source data (every issue a <see cref="FhirConnectIssueCategory.Configuration"/> one or <c>unmapped-source</c>: F215;
/// a resource of a type or code the mappings do not cover; or a <see cref="FhirConnectIssueCategory.SourceData"/> one no
/// mapping raised, without a <see cref="FhirConnectIssue.MappingName"/>: the engine's whole-resource scan, F219), fails
/// with <see cref="UnreadSubjectError"/> when it reports
/// an <c>unresolved-reference</c> issue (another server's Patient, or a subject of another type: hydration could give it
/// content, but there is nothing the job reads, so it cannot be decided), and fails with
/// <see cref="SourceDataLossError"/> when it reports any other loss (an invalid value, a limit, ...). When the
/// hydrated conversion is admitted, the Patient read is also converted alone, where it is the root, as the JSON value
/// the Bundle embeds (<see cref="FhirHydrationBundle.TryCreate"/>'s <c>patientValue</c>, not the response with its
/// surrounding whitespace): if the engine does not admit it (it drops such a Patient from the Bundle: a <c>meta</c> holding an empty object or a duplicate member, say),
/// the entry fails with <see cref="PatientNotAdmittedError"/>, whatever it maps and whatever subject the Bundle names (a
/// reference elsewhere in the resource can still name that Patient), so it is never skipped as unmapped. If the engine
/// admits it but the hydrated conversion does not name it as the subject (a reference to it names another version than
/// the one read, so no subject is established), the entry fails with <see cref="RefusedError"/>, as the committer refuses a
/// conversion without a subject of the source, whatever it maps. F220: when the probe maps nothing and reports no loss
/// (the test above), a Patient read that gives no usable bytes of the Patient (404 or 410, too large, or not that
/// Patient, each known before anything is converted with it) adds nothing a mapping could read, so the entry is
/// <see cref="FhirSyncItemOutcome.Skipped"/> with nothing recorded instead; so is one that names no subject when the
/// hydration too maps nothing and reports no loss (F220-r1). F220-r2: every admission refusal fails closed, whatever the
/// probe gave: a Patient not admitted alone fails with <see cref="PatientNotAdmittedError"/> (the engine may drop only
/// its entry and map the rest of the Bundle), and a hydration the engine does not admit at all (one whose Patient it
/// withholds for a security label, or past its compact-input cap, a limit it checks first) is refused with
/// <see cref="RefusedError"/>, so a security-labelled or malformed Patient of an otherwise unmapped resource fails
/// visibly rather than being skipped. A hydration that names no subject yet maps something or reports a loss is refused
/// with <see cref="RefusedError"/>; a transport failure still stops the run, and entry bytes the Bundle cannot hold still
/// fail.
/// A hydrated
/// conversion that is admitted, names the Patient and maps nothing commits nothing (no empty composition is ever
/// committed) and has two outcomes: when it reports no loss of source data (the same test) it is
/// <see cref="FhirSyncItemOutcome.Skipped"/> with nothing recorded; when it does (the Patient's mapped data in a form the
/// engine does not carry, the resource's own data in such a form, a limit, a reference to the Patient naming another
/// version than the one read, say), the entry fails with <see cref="SourceDataLossError"/>, holding the checkpoint while
/// its receipt is pending. Any other conversion is committed, and the committer's outcome
/// counts as committed, updated or replayed. A deletion is skipped in <see cref="FhirSyncDeleteMode.Ignore"/> mode, and
/// in <see cref="FhirSyncDeleteMode.Delete"/> mode applied to the associated composition
/// (<see cref="FhirSourceCommitter.DeleteAsync"/>; skipped when there is none, failed with
/// <see cref="PatientRelinkedError"/> when the composition's EHR is no longer its Patient's, including when the store
/// refused an attempt because the EHR was not linked to that Patient when it wrote and no later attempt succeeded or was
/// refused as overtaken, and when an attempt that pinned the Patient ended with any other problem while the EHR's link,
/// read again, was no longer exactly that Patient's, and with
/// <see cref="DeletionOvertakenError"/> when a retry finds a newer composition version than the one the deletion was
/// planned against). Either refusal stands: it is on the receipt, so every later attempt (in any later run) repeats it
/// with the same text and without planning or writing, until the deletion is superseded (below) or its receipt fails for
/// good, never re-planned against whatever Patient or version the store holds by then; a later attempt that fails for
/// another reason (a stored version it cannot be ordered against, contention) records the refusal's text again rather
/// than its own, so the refusal is never erased.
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
/// Erased sources. An entry whose source version, resource or Patient a physical delete erased
/// (<see cref="IPhysicalDelete"/>) is refused by the store, at its commit (<see cref="CommitResult.SourcePurged"/>, which
/// the committer answers with <see cref="ContributionCommitter.SourcePurgedMessage"/>) or, when it fails before any commit,
/// at its failure record (<see cref="SourcePurgedException"/>), and counts <see cref="FhirSyncItemOutcome.Purged"/>:
/// nothing is written or recorded (no receipt names the erased source), it is never retried, it holds no checkpoint and
/// defers no newer version, each of which meets the store's check in its turn. It counts the store's refusals only: an
/// erased version a newer version supersedes is <see cref="FhirSyncItemOutcome.Skipped"/> (supersession comes first, and
/// it reaches no store), and the write-time check still stands for every write.
/// </para>
/// <para>
/// Failures. An entry that fails (not admitted, refused by the committer, a Patient the source does not have, a Patient
/// read that is not that Patient or is larger than <see cref="FhirSyncTenant.MaxResponseBytes"/>, a Patient the engine
/// does not admit when converted alone, a conversion that maps nothing while it reports a loss of source data,
/// content that depends on
/// a subject the job does not read) is recorded with
/// <see cref="IIngestionStore.RecordFailureAsync"/> with a fixed sentence
/// chosen by the kind of failure (never a problem's or the engine's text) and the tenant's
/// <see cref="FhirSyncTenant.MaxAttempts"/>; it does not stop the run. A refusal under the VERSIONED_COMPOSITION invariants
/// (an update whose COMPOSITION has another root archetype, or a category of the other persistence, than the version it
/// follows) is recorded with its own fixed sentence, <see cref="ArchetypeChangedError"/> or
/// <see cref="PersistenceChangedError"/>, rather than <see cref="RefusedError"/>, and retried as any failure: correcting
/// the mapping lets a later attempt commit. An entry with a foreign <c>fullUrl</c> (not the
/// source's URL of its resource) fails before anything else is decided for it and touches no receipt: its key names a
/// version of this source it may not be, so recording on that receipt could spend the real version's attempts (failing
/// it for good before it is read) or replace its error. It is never replayed, skipped (in
/// <see cref="FhirSyncDeleteMode.Ignore"/> mode too) or deferred, defers no newer version, counts
/// <see cref="FhirSyncItemOutcome.Failed"/>, and does not hold the checkpoint (it has no receipt to retry); the run view
/// says so with <see cref="ForeignFullUrlError"/> as its <see cref="FhirSyncRunView.ForeignEntryError"/>, in every run that
/// reads it, whether or not the checkpoint advanced (its <see cref="FhirSyncRunView.Reason"/> is unaffected): every foreign
/// entry of a completed walk is counted before any other entry is handled, so a run that stops at an earlier entry still
/// reports it. A recorded
/// failure counts <see cref="FhirSyncItemOutcome.Failed"/>
/// while its receipt stays <see cref="ReceiptState.Pending"/>, and <see cref="FhirSyncItemOutcome.Poison"/> on the attempt
/// that makes it <see cref="ReceiptState.Failed"/> (once per source version); when the store answers with a
/// <see cref="ReceiptState.Committed"/> receipt (<c>$commit</c> committed the same version meanwhile, and a committed
/// receipt is never failed) it counts <see cref="FhirSyncItemOutcome.Replayed"/>. While a failed entry's receipt is still
/// <see cref="ReceiptState.Pending"/> the checkpoint does not advance, so the next run reads the entry again; once the
/// receipt is <see cref="ReceiptState.Failed"/> (poison) it no longer holds the checkpoint back. The run itself stops
/// as <see cref="FhirSyncRunOutcome.Failed"/>, with the checkpoint unchanged and nothing recorded for the entry at hand,
/// when the walk stops (for a reason other than a window or page too large, or for <see cref="WindowTooDense"/> or
/// <see cref="PageTooLarge"/>), a Patient read
/// fails for a reason other than 404, 410 or a response too large (the client's fixed reason) and no version stored
/// during the read supersedes the entry, the run
/// exceeds <see cref="FhirSyncTenant.RunTimeout"/>, or the tenant's FHIR Connect configuration changed under it. A run
/// converts with the engine snapshot it was admitted with (the one <see cref="FhirConnectEngineRegistry"/> held for the
/// tenant when its refusals were checked), the probe and the hydrated conversion of every entry alike, so a reload during
/// an entry (its Patient read, say) never mixes two engines in one entry; an entry about to be converted while the
/// registry holds another snapshot (a reload or a removal installed meanwhile) stops the run with
/// <see cref="ConfigurationChanged"/> before anything is converted, read or recorded for it, and the next run converts
/// it with the new engine. Patient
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
/// Every entry's outcome and the run's duration are recorded on <see cref="FhirSyncMetrics"/>. Every conversion the run
/// commits (committed or updated) reports its fidelity and issues (AGENTS.md: never drop data silently): the run view
/// counts the lossy ones (<see cref="FhirSyncCounts.Lossy"/>) and their issues by F130 category
/// (<see cref="FhirSyncRunView.IssueCategories"/>), and the meter counts both, never an issue's text, path or code.
/// Holds no state between runs; as thread-safe as its dependencies.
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
    public const string PageTooLarge =
        "A history page is larger than MaxResponseBytes even in the shortest window a run reads; lower PageSize or raise MaxResponseBytes.";

    public const string NotAdmittedError = "The FHIR resource version was not admitted or could not be converted.";
    public const string IdentityMismatchError = "The FHIR resource's identity is not the one its history entry names.";
    public const string PatientMissingError = "The FHIR source has no Patient the resource names (404 or 410).";
    public const string NotThePatientError = "The FHIR source's answer to the Patient read is not that Patient.";
    public const string PatientNotAdmittedError = "The FHIR Connect engine did not admit the FHIR source's Patient.";
    public const string PatientTooLargeError = "The FHIR source's response is larger than the sync job reads (MaxResponseBytes).";
    public const string RefusedError = "The FHIR resource version was refused: not admitted, no Patient of this source, or not conformant to the template.";
    public const string ContendedError = "Concurrent commits of the FHIR resource or its Patient kept conflicting with the sync job.";
    public const string NotModifiableError = "The Patient's EHR is not modifiable.";
    public const string NotCommittedError = "The FHIR resource version could not be committed.";
    public const string PatientRelinkedError = "The deleted FHIR resource's EHR is no longer linked to the Patient its composition was committed for.";
    public const string DeletionOvertakenError = "The deleted FHIR resource's composition got a newer version after the deletion was planned.";
    public const string UnreadSubjectError = "The FHIR resource's content depends on a subject the sync job does not read from its source.";
    public const string SourceDataLossError = "The FHIR resource version maps nothing, and its conversion reports source data it did not carry.";
    public const string ForeignFullUrlError = "The history entry's fullUrl is not the FHIR source's URL of its resource.";
    public const string UnorderedError = FhirSourceCommitter.UnorderedSourceVersion;
    public const string NoSourceVersionError = FhirSourceCommitter.NoStoredSourceVersion;

    // The committer's VERSIONED_COMPOSITION refusals (VersionedCompositionRules), each recorded with its own fixed text, so
    // the failed receipts listing names the rule rather than the generic refusal.
    public const string ArchetypeChangedError = VersionedCompositionRules.ArchetypeChanged;
    public const string PersistenceChangedError = VersionedCompositionRules.PersistenceChanged;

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
        if (Refusal(request.TenantId, out FhirSyncTenant? tenant, out FhirConnectTenantEngine? engine) is { } refusal)
        {
            return refusal;
        }

        long started = _timeProvider.GetTimestamp();
        var run = new Run(tenant!, engine!, _metrics);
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

    // Whether an issue says source content a mapping reads was lost, so a conversion that maps nothing while reporting it is
    // not unmapped (F215). Not a loss: a Configuration issue (the mappings or template, never the source's content: F130),
    // unmapped-source (admitted content no mapping covers, which is what an unmapped resource reports), and a SourceData
    // issue no mapping raised (F219: no MappingName; the engine's whole-resource scan of an element without its R4 JSON
    // form or of a member R4 does not define, an entry that is not read, an invalid fullUrl; a mapping that reads such a
    // position reports it again under its own name). Every other issue is: a SourceData issue a mapping raised (an
    // invalid value, a party reference of another type, a withheld resource, ...), an unresolved reference whoever raised
    // it, every Limit, the scan's included (its rejected-position cap reads none of the source, and the list's truncation
    // summary may hide a mapping's issue), and an Unclassified one (FHIR → openEHR classifies every issue: fails closed).
    private static bool IsLoss(FhirConnectIssue issue) =>
        issue.Category != FhirConnectIssueCategory.Configuration
        && !string.Equals(issue.Code, FhirConnectIssueCodes.UnmappedSource, StringComparison.Ordinal)
        && (issue.Category != FhirConnectIssueCategory.SourceData || issue.MappingName is not null || IsUnresolvedReference(issue));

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
        // The refusals were checked before the run, and the run converts with the engine it was admitted with; met now,
        // the tenant's configuration changed under it.
        OpenEhrProblem.NotSupported or OpenEhrProblem.Invalid => Step.Stop(ConfigurationChanged),

        // The committer's ordering refusals (FhirSourceCommitter's remarks), each with its fixed text.
        OpenEhrProblem.VersionConflict { Message: UnorderedError } => Step.Fail(UnorderedError),
        OpenEhrProblem.VersionConflict { Message: NoSourceVersionError } => Step.Fail(NoSourceVersionError),

        // The update breaks a VERSIONED_COMPOSITION invariant against the version it follows: the first rule it breaks
        // (the committer lists them in a fixed order). Retryable as every refusal: correcting the mapping (or the stored
        // composition) lets a later attempt commit it.
        OpenEhrProblem.Unprocessable { Errors: [ArchetypeChangedError, ..] } => Step.Fail(ArchetypeChangedError),
        OpenEhrProblem.Unprocessable { Errors: [PersistenceChangedError, ..] } => Step.Fail(PersistenceChangedError),
        OpenEhrProblem.Unprocessable => Step.Fail(RefusedError),

        // The store refused an erased source (or its Patient): terminal, nothing to record (FhirSyncItemOutcome.Purged).
        OpenEhrProblem.AlreadyExists { Message: ContributionCommitter.SourcePurgedMessage } => Step.Done(FhirSyncItemOutcome.Purged),
        OpenEhrProblem.AlreadyExists => Step.Fail(ContendedError),
        OpenEhrProblem.NotModifiable => Step.Fail(NotModifiableError),
        _ => Step.Fail(NotCommittedError),
    };

    // engine: the tenant's engine snapshot the run is admitted with, which converts every entry of the run.
    private OpenEhrProblem? Refusal(TenantId tenantId, out FhirSyncTenant? tenant, out FhirConnectTenantEngine? engine)
    {
        tenant = null;
        engine = null;
        if (!_committer.StorageEnforcesPreconditions || _checkpoints is null || _ingestion is not IIngestionReceiptQuery)
        {
            return new OpenEhrProblem.NotSupported(UnsafeStorage);
        }

        if (!_settings.TryGetTenant(tenantId, out tenant) || !tenant.Enabled)
        {
            return new OpenEhrProblem.NotSupported(NotEnabled);
        }

        if (!_engines.TryGet(tenantId, out engine))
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

        // Another server's entry (or another resource's) fails as an item, not the walk: the rest of the window is the
        // source's own and is still applied. Its key names a version of this source the entry may not be, so it touches no
        // receipt: recording on one would spend the attempts of the real version (failing it for good before that version
        // is read, which would then be skipped) or overwrite its error, and no receipt of the key makes the entry replayed
        // or skipped. So it is decided before anything else (Ignore mode, a receipt, an older failure), counts failed,
        // defers nothing and holds nothing (it has no receipt to retry): the run view's ForeignEntryError diagnoses it, in
        // every run that reads it. All of them are counted before any valid entry is handled, so the diagnosis does not
        // depend on where they sort: a run that stops at an earlier entry still reports them.
        foreach (FhirHistoryEntry _ in entries.Where(entry => entry.HasForeignFullUrl))
        {
            run.Count(FhirSyncItemOutcome.Failed);
            run.HasForeignEntry = true;
        }

        SourceVersionKey?[] keys = [.. entries.Select(entry => entry.HasForeignFullUrl ? null : KeyOf(tenant, entry))];
        var versions = new FhirWalkVersions(_ingestion, tenant.TenantId, keys);
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].HasForeignFullUrl)
            {
                continue;
            }

            if (await HandleEntryAsync(run, entries[i], versions, i, cancellationToken).ConfigureAwait(false) is { } stop)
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

    // Walks run.Window; while the walk stops only because the window has more pages or bytes than one run reads, or a page
    // larger than one response holds, halves the window's span after floor (the checkpoint, else the window's start) and
    // walks again (FhirSyncWindow.TryShrink), so a backlog larger than one run is caught up over successive runs, each
    // moving the checkpoint to the end of the window it completed. Every walk's pages count toward run.PagesRead. A window
    // at the minimum span that still does not fit stops the run with PageTooLarge when its last walk stopped at a page too
    // large, else with WindowTooDense.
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
            if (walk is not FhirHistoryWalk.Stopped
                {
                    Reason: FhirHistoryWalker.TooManyPages or FhirHistoryWalker.TooManyBytes or FhirHistoryWalker.ResponseTooLarge,
                } overflowed)
            {
                return walk;
            }

            if (!run.Window.TryShrink(floor, out FhirSyncWindow? shrunk))
            {
                // The operator's action differs: a page too large for one response needs fewer entries per page or a
                // larger response bound; too many pages or bytes need larger walk bounds.
                return overflowed with { Reason = overflowed.Reason == FhirHistoryWalker.ResponseTooLarge ? PageTooLarge : WindowTooDense };
            }

            run.Window = shrunk;
        }
    }

    // Handles one entry of the source's own (not a foreign one, which RunAsync counted), the walk's entry number index;
    // returns why the run stops, or null to go on. versions answers whether a newer version of the entry's resource in the
    // walk is committed (FhirWalkVersions).
    private async Task<string?> HandleEntryAsync(
        Run run, FhirHistoryEntry entry, FhirWalkVersions versions, int index, CancellationToken cancellationToken)
    {
        FhirSyncTenant tenant = run.Tenant;
        SourceVersionKey key = KeyOf(tenant, entry);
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
            SourceReceipt failed;
            try
            {
                failed = await _ingestion
                    .RecordFailureAsync(tenant.TenantId, key, standing ?? error, tenant.MaxAttempts, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SourcePurgedException)
            {
                // A physical delete erased the source version or its resource: the store records nothing for it (no
                // receipt names it again), so the entry ends here, terminal and holding nothing.
                run.Count(FhirSyncItemOutcome.Purged);
                return null;
            }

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
        if (step.Commit is { } commit)
        {
            run.CountConversion(commit);
        }

        return null;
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

        // Ordered first, against the stored composition (a newer version $commit or an earlier run committed, whether or
        // not the walk holds it): a superseded version is skipped before its conversion, its Patient read and any refusal
        // that depends on its subject, which may have moved on with the newer version (a relink, then a $commit for the
        // new Patient), so it never fails and holds the checkpoint for a Patient or EHR it will never be applied to. The
        // commit orders again, atomically with its write.
        if (await IsSupersededAsync(tenant, entry, cancellationToken).ConfigureAwait(false))
        {
            return Step.Done(FhirSyncItemOutcome.Skipped);
        }

        // Ordered again before a failure is recorded: a newer version stored while this one was converted or its Patient
        // read (a relink and a $commit for the new Patient, say) supersedes it, yet a failure decided before the commit's
        // ordered write (the Patient missing or too large, a subject the job does not read, a refusal for its subject)
        // never meets that order and would hold the checkpoint for a version that will never be applied.
        Step step = await ConvertAndCommitAsync(run, entry, cancellationToken).ConfigureAwait(false);
        return step.Error is not null && await SupersededAsync(tenant, entry, cancellationToken).ConfigureAwait(false) is { } superseded
            ? superseded
            : step;
    }

    private Task<bool> IsSupersededAsync(FhirSyncTenant tenant, FhirHistoryEntry entry, CancellationToken cancellationToken) =>
        _committer.IsSupersededAsync(tenant.TenantId, KeyOf(tenant, entry), entry.LastUpdated, cancellationToken);

    // The entry ordered again after it was handled, before an item failure is recorded: null when no stored version
    // supersedes it; else replayed when that version is this very one ($commit committed it meanwhile, as recording the
    // failure would have found) and skipped otherwise, nothing recorded either way.
    private async Task<Step?> SupersededAsync(FhirSyncTenant tenant, FhirHistoryEntry entry, CancellationToken cancellationToken)
    {
        if (!await IsSupersededAsync(tenant, entry, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        SourceReceipt? receipt = await _ingestion.GetReceiptAsync(tenant.TenantId, KeyOf(tenant, entry), cancellationToken).ConfigureAwait(false);
        return Step.Done(receipt?.State == ReceiptState.Committed ? FhirSyncItemOutcome.Replayed : FhirSyncItemOutcome.Skipped);
    }

    // Converts the entry (hydrating it with its Patient when the engine names one) and commits it, ordered; the step to
    // take, before UpsertAsync orders a failure again. Every conversion is the run's engine's (run.Engine), so a reload
    // during the entry (its Patient read, say) never mixes two engines in one entry; an entry about to be converted while
    // the registry holds another engine than the run's stops the run instead (ConfigurationChanged), before anything is
    // converted, read or recorded for it, so no entry is converted with an engine already replaced when it started.
    private async Task<Step> ConvertAndCommitAsync(Run run, FhirHistoryEntry entry, CancellationToken cancellationToken)
    {
        FhirSyncTenant tenant = run.Tenant;
        if (!_engines.TryGet(tenant.TenantId, out FhirConnectTenantEngine? current) || !ReferenceEquals(current, run.Engine))
        {
            return Step.Stop(ConfigurationChanged);
        }

        OpenEhrResult<FhirConversion> probe = await _committer
            .ConvertAsync(run.Engine, tenant.TenantId, entry.Resource, FhirVersion.R4, tenant.TemplateId, cancellationToken)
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

        FhirConversion conversion = probe.Value;
        if (HydrationPatient(tenant, entry, result) is { } patientId)
        {
            // F215b: whenever the engine names a readable Patient of the source, the entry is decided on its hydrated
            // conversion, never on the probe's emptiness: a mapping can read the hydration Bundle's Patient entry directly
            // (entry.resource.ofType(Patient)...), following no reference, so a probe that maps nothing and reports no
            // unresolved reference does not show that hydration cannot add content. The cost is one Patient read for
            // every such resource, mapped or not.
            //
            // F220: when the probe maps nothing and reports no loss, the Patient can matter only to a mapping that reads the
            // Bundle's Patient entry, and a Patient read that gives no usable bytes of it (404 or 410, too large, or not that
            // Patient, each known before anything is converted with it) has nothing to add: the entry is skipped, as it was
            // before every named Patient was read, rather than failed for a read nothing needs. F220-r2: a Patient that is
            // read is always converted with the resource, and every admission refusal fails closed as before F220 (not
            // admitted alone -> PatientNotAdmittedError; withheld, or a hydration not admitted -> RefusedError): an
            // admission refusal does not show that the Patient adds nothing, since the engine may refuse the Bundle for a
            // limit before it looks at the Patient, or drop only the Patient's entry and map the rest. Otherwise (the probe
            // maps something or reports a loss) each read failure fails the entry. A transport failure stops the run either
            // way: it is retryable, and says nothing about the Patient.
            bool unmappedAlone = IsEmpty(result) && !result.Issues.Any(IsLoss);
            Step PatientUnreadable(string error) => unmappedAlone ? Step.Done(FhirSyncItemOutcome.Skipped) : Step.Fail(error);

            // A versioned subject reference resolves only to the version it names, so when every reference to the Patient in
            // the resource's own top-level subject elements names one version, it is read (its history URL, built from the
            // configured base and the validated id and version) and must be the one answered; otherwise the current Patient.
            string? patientVersion = FhirHydrationBundle.SubjectVersion(tenant.Source.SourceBaseUrl, entry, patientId);
            string patientPath = patientVersion is null ? $"{PatientType}/{patientId}" : $"{PatientType}/{patientId}/_history/{patientVersion}";
            var patientUri = new Uri($"{tenant.Source.SourceBaseUrl}/{patientPath}", UriKind.Absolute);
            FhirSourceRead read = await _client.GetAsync(tenant.TenantId, patientUri, cancellationToken).ConfigureAwait(false);
            byte[]? bundle;
            byte[]? patientValue;
            switch (read)
            {
                case FhirSourceRead.Succeeded succeeded:
                    if (!FhirHydrationBundle.TryCreate(
                        tenant.Source.SourceBaseUrl, entry, patientId, patientVersion, succeeded.Body, out bundle, out patientValue, out FhirHydrationBundle.Refusal refusal))
                    {
                        // Not the Patient requested; or the entry's resource bytes are not one JSON value the Bundle can
                        // hold, so it cannot be converted with its Patient, whatever the Patient read (never thrown): the
                        // entry's own failure, not the Patient's.
                        return refusal == FhirHydrationBundle.Refusal.UnreadableEntry ? Step.Fail(NotAdmittedError) : PatientUnreadable(NotThePatientError);
                    }

                    break;
                case FhirSourceRead.NotFound or FhirSourceRead.Gone:
                    return PatientUnreadable(PatientMissingError);
                case FhirSourceRead.TooLarge:
                    // This Patient's answer is over the response bound every time, not a failure of the source or the
                    // network: the entry fails (and holds the checkpoint until it is poison), not the run.
                    return PatientUnreadable(PatientTooLargeError);
                case FhirSourceRead.Failed failed:
                    // The source or the network failed, not the entry: nothing is recorded against it, and the run stops
                    // regardless of whether a version stored during the read supersedes it.
                    return Step.Stop(failed.Reason);
                default:
                    throw new InvalidOperationException($"The FHIR source client returned an unknown outcome: {read.GetType().Name}.");
            }

            OpenEhrResult<FhirConversion> hydrated = await _committer
                .ConvertAsync(run.Engine, tenant.TenantId, bundle, FhirVersion.R4, tenant.TemplateId, cancellationToken)
                .ConfigureAwait(false);
            if (!hydrated.IsSuccess)
            {
                return ProblemStep(hydrated.Problem);
            }

            conversion = hydrated.Value;

            // Whether the engine admitted the Patient entry is decided on the Patient read alone, not on the hydrated
            // result. The engine reads a resource only whole (FhirConnect's SourceAdmission): one whose id, meta or
            // contained resources lack their R4 JSON form (an empty object, a duplicate member) is not read, and a Bundle
            // entry it does not read is dropped with an ordinary source-data warning that no structured field tells from a
            // lossy one at the same path, and that a full issue list may only count. Nor does the subject tell: a
            // reference elsewhere in the resource (an absolute one in a contained Bundle) can still name that Patient once
            // its entry is dropped. Converted alone, the same bytes are the root, and the engine reports an admitted root
            // (SourceRoot) only when it read it; so an admitted hydration whose Patient is not admitted alone fails,
            // whatever it maps. A hydration the engine does not admit at all is refused by the committer below, whatever the
            // probe gave (F220-r2): the refusal may be the Bundle's own (past the engine's compact-input cap, a limit the
            // engine checks before a Patient's security label), so it is never attributed to the Patient. The probe is
            // the Patient's JSON value exactly as the Bundle embeds it, not the response: the engine bounds its raw input
            // including formatting, and a tenant may raise MaxResponseBytes past that bound, so a valid Patient padded with
            // whitespace is admitted in the Bundle yet would not be alone.
            if (conversion.Result.SourceAdmitted)
            {
                OpenEhrResult<FhirConversion> patient = await _committer
                    .ConvertAsync(run.Engine, tenant.TenantId, patientValue, FhirVersion.R4, tenant.TemplateId, cancellationToken)
                    .ConfigureAwait(false);
                if (!patient.IsSuccess)
                {
                    return ProblemStep(patient.Problem);
                }

                // F220-r2: whatever the probe gave. The engine may have dropped only the Patient's entry and mapped the rest
                // of the Bundle (a mapping of the resource's own entry, say), so this is never taken as an unmapped entry.
                if (!patient.Value.Result.SourceAdmitted)
                {
                    return Step.Fail(PatientNotAdmittedError);
                }

                // The Patient is admitted, yet the engine does not name it as the subject (a reference to it names another
                // version than the one read, so it establishes none): the committer's refusal for want of a subject of
                // this source, whatever it maps, rather than a skip as unmapped. F220-r1: skipped only when the probe and
                // the hydration both map nothing and report no loss (IsEmpty: and no fatal or error issue), so that the
                // Patient it did not resolve to added nothing; content or lost data from a Patient version the resource does
                // not name is refused, never committed or skipped.
                if (HydrationPatient(tenant, entry, conversion.Result) != patientId)
                {
                    return unmappedAlone && IsEmpty(conversion.Result) && !conversion.Result.Issues.Any(IsLoss)
                        ? Step.Done(FhirSyncItemOutcome.Skipped)
                        : Step.Fail(RefusedError);
                }
            }

            // Committing a conversion that maps nothing would file an empty composition in the Patient's EHR. This one ran
            // with the Patient, so nothing more can be resolved: when it reports no loss (IsLoss, as for a probe without a
            // readable Patient) the resource is unmapped. When it reports one (the Patient's mapped data in a form the
            // engine does not carry, the resource's own, a limit, a reference to the Patient naming another version than
            // the one read, say), it fails and holds the checkpoint rather than being skipped past lost data with no
            // receipt.
            if (IsEmpty(conversion.Result))
            {
                return conversion.Result.Issues.Any(IsLoss)
                    ? Step.Fail(SourceDataLossError)
                    : Step.Done(FhirSyncItemOutcome.Skipped);
            }
        }
        else if (IsEmpty(result))
        {
            // No readable Patient of this source is named, so the probe is the only conversion and decides: maps nothing
            // and reports no loss -> unmapped; an unresolved reference -> hydration could give it content, yet there is no
            // Patient of this source to read, so whether it is unmapped cannot be decided; any other loss -> lost data.
            // Either failure holds the checkpoint rather than skipping past it.
            if (!result.Issues.Any(IsLoss))
            {
                return Step.Done(FhirSyncItemOutcome.Skipped);
            }

            return Step.Fail(result.Issues.Any(IsUnresolvedReference) ? UnreadSubjectError : SourceDataLossError);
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

        // What this run wrote carries the conversion's fidelity and issues; a replay wrote nothing.
        CommitFhirView commit = committed.Value;
        return commit.Outcome switch
        {
            CommitFhirOutcome.Created => Step.Written(FhirSyncItemOutcome.Committed, commit),
            CommitFhirOutcome.Updated => Step.Written(FhirSyncItemOutcome.Updated, commit),
            CommitFhirOutcome.Replayed => Step.Done(FhirSyncItemOutcome.Replayed),
            var other => throw new InvalidOperationException($"The committer returned an unknown outcome: {other}."),
        };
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

    private sealed class Run(FhirSyncTenant tenant, FhirConnectTenantEngine engine, FhirSyncMetrics metrics)
    {
        private FhirSyncCounts _counts = FhirSyncCounts.None;
        private FhirSyncIssueCategories _issueCategories = FhirSyncIssueCategories.None;

        public FhirSyncTenant Tenant { get; } = tenant;

        // The tenant's engine snapshot the run was admitted with: it converts every entry of the run.
        public FhirConnectTenantEngine Engine { get; } = engine;

        public FhirSyncWindow Window { get; set; } = new(tenant.InitialStart, tenant.InitialStart);

        public int PagesRead { get; set; }

        public bool HasPendingFailure { get; set; }

        // An entry with a foreign fullUrl failed in this run (recording nothing, so only the run view diagnoses it).
        public bool HasForeignEntry { get; set; }

        // The resources one of whose versions failed in this run and will be retried: their newer versions are deferred.
        public HashSet<SourceResourceKey> PendingResources { get; } = [];

        public void Count(FhirSyncItemOutcome outcome)
        {
            _counts = _counts.Add(outcome);
            metrics.RecordItem(Tenant.TenantId, outcome);
        }

        // The conversion of an entry this run committed or updated: lossy unless the engine reported it lossless (which
        // it does exactly when there is no issue), and its issues by category, never their text.
        public void CountConversion(CommitFhirView commit)
        {
            bool lossy = commit.Fidelity != Fidelity.Lossless;
            if (lossy)
            {
                _counts = _counts.AddLossy();
            }

            foreach (FhirConnectIssue issue in commit.Issues)
            {
                _issueCategories = _issueCategories.Add(issue.Category);
            }

            metrics.RecordConversion(Tenant.TenantId, lossy, commit.Issues);
        }

        public FhirSyncRunView Completed(bool advanced, string? reason) =>
            new(Tenant.TenantId, FhirSyncRunOutcome.Completed, Window, PagesRead, _counts, advanced, reason, ForeignEntryError)
            {
                IssueCategories = _issueCategories,
            };

        public FhirSyncRunView Failed(string reason) =>
            new(Tenant.TenantId, FhirSyncRunOutcome.Failed, Window, PagesRead, _counts, CheckpointAdvanced: false, reason, ForeignEntryError)
            {
                IssueCategories = _issueCategories,
            };

        private string? ForeignEntryError => HasForeignEntry ? ForeignFullUrlError : null;
    }

    /// <summary>
    /// What handling one entry came to: an outcome, a failure to record, or a reason to stop the run; for an entry this
    /// run committed (<see cref="FhirSyncItemOutcome.Committed"/> or <see cref="FhirSyncItemOutcome.Updated"/>), the
    /// commit, whose conversion's fidelity and issues the run reports.
    /// </summary>
    private readonly record struct Step(FhirSyncItemOutcome Outcome, string? Error, string? StopReason)
    {
        public CommitFhirView? Commit { get; init; }

        public static Step Done(FhirSyncItemOutcome outcome) => new(outcome, null, null);

        public static Step Written(FhirSyncItemOutcome outcome, CommitFhirView commit) => new(outcome, null, null) { Commit = commit };

        public static Step Fail(string error) => new(FhirSyncItemOutcome.Failed, error, null);

        public static Step Stop(string reason) => new(FhirSyncItemOutcome.Failed, null, reason);
    }
}
