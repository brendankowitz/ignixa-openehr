// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Converts a FHIR source as <c>$toopenehr</c> does, then commits the COMPOSITION to the EHR of the source's Patient
/// through the same planning, template gate and committer as the composition routes (rulings 4, 5, 6 and 10): the body
/// of <c>$commit</c> (<see cref="CommitFhirHandler"/>), shared with the FHIR sync job so both ingress paths commit a
/// source version the same way.
/// </summary>
/// <remarks>
/// <para>
/// Admission (ruling 6): the commit goes ahead only when the engine admitted the source
/// (<see cref="FhirConnectResult{T}.SourceAdmitted"/>) and no issue is fatal or an error (a COMPOSITION is then always
/// produced: the engine yields none only with a fatal issue). Admission is of the source as a whole: entries it dropped
/// are warnings among the issues, which do not block the commit and are returned with it. Otherwise the answer is
/// <see cref="OpenEhrProblem.Unprocessable"/> listing every reason, each a fixed sentence: the admission sentence, and one
/// sentence per fatal or error issue naming its severity, its F130 category (as the Parameters writer's category code:
/// <c>configuration</c>, <c>source-data</c>, <c>limit</c> or <c>unclassified</c>) and its engine code when the code is
/// one of the engine's fixed codes (<see cref="FhirConnectParametersJson"/>'s allowlist; any other code
/// is left out, the sentence keeping severity and category), so the redacted
/// refusal keeps the structure a client needs to tell a mapping problem from a source problem or a limit (the codes are
/// the engine's fixed vocabulary; an issue's FHIR path and pointer can be the mapping's own text and its message can
/// quote the mapping file, so none of them is repeated).
/// </para>
/// <para>
/// Subject (ruling 5): the engine must name the source's Patient (<see cref="FhirConnectResult{T}.Subject"/> of type
/// Patient), and a Patient named by an absolute reference must be on the tenant's FHIR source (its REST base the
/// tenant's, <see cref="FhirIntegrationTenant.IsSourceRestBase"/>), else Unprocessable. The EHR is the one linked to
/// the subject (namespace the source base URL as configured, id the Patient's logical id);
/// when there is none, the EHR is created with an EHR_STATUS naming it (<see cref="FhirSubjectReference.ForPatient"/>,
/// otherwise the default status) in the same contribution as the COMPOSITION, so a refused commit creates no EHR. The
/// entries' subject is linked to the Patient as for <c>$toopenehr</c>. The subject link matches the namespace and id
/// value alone, so an EHR it finds (here and for a replay) must also have a FHIR Patient link as its subject
/// (<see cref="FhirSubjectReference.IsPatientLink"/>: type <c>PERSON</c>, <c>GENERIC_ID</c> scheme <c>fhir</c>), else
/// Unprocessable with nothing written: an EHR whose subject has the same key in another scheme (a medical record
/// number, say) or of another party type is someone else's.
/// </para>
/// <para>
/// Receipt and association (rulings 4 and 10): when the source root has a logical id and a version id, the receipt of
/// that source version is read first, and a committed one is replayed (<see cref="CommitFhirOutcome.Replayed"/>: the
/// composition version its contribution committed, nothing written) when that contribution is in the EHR linked to this
/// request's Patient and its composition's <c>FEEDER_AUDIT</c> names this request's Patient as the one it was committed
/// for; otherwise (the version was committed for another Patient, or its EHR was relinked since) the answer
/// is Unprocessable and nothing of the commit is returned. A receipt whose contribution does not hold exactly one
/// COMPOSITION version with content (one another writer recorded; <c>$commit</c> never makes such a contribution) names
/// nothing to replay: <see cref="OpenEhrProblem.AlreadyExists"/> (409, the request conflicts with what is stored; there
/// is no server-error problem) with a fixed message, nothing written. Otherwise the resource's association decides:
/// none creates a new versioned COMPOSITION; one in the subject's EHR updates its composition (the next version of its
/// latest, change type modification); one in another EHR is Unprocessable. The commit records the receipt and the
/// association with the association read as its precondition. A root without a logical id or version id commits a new
/// COMPOSITION without any ingestion write and with a fixed warning, so such a commit is not idempotent. When the root has
/// a logical id, the COMPOSITION carries the resource's identity and the Patient it is committed for as its
/// <c>FEEDER_AUDIT</c> (<see cref="FhirSourceFeederAudit"/>), written in the same commit as the receipt.
/// </para>
/// <para>
/// Concurrency: a commit a concurrent writer invalidated after this one read the store (the subject got an EHR, the
/// subject's EHR was relinked to another subject, the association changed, the associated composition got a new
/// version, or the template the COMPOSITION was validated against was replaced or deleted,
/// <see cref="CommitResult.TemplateChanged"/>: the catalog's entry for it is evicted, so the replan validates against the
/// template as stored then, and answers its findings, <see cref="OpenEhrProblem.Unprocessable"/>, when the COMPOSITION no
/// longer conforms) is planned again from the receipt read, at most <see cref="MaxAttempts"/> attempts in all; then the answer
/// is <see cref="OpenEhrProblem.AlreadyExists"/> (409) with a fixed message. A receipt committed concurrently is answered
/// as a replay. Every commit states the whole FHIR Patient link it found the EHR by
/// (<see cref="ContributionWrite.ExpectedSubject"/>, its key, and <see cref="ContributionWrite.ExpectedSubjectLink"/>, the
/// key with the <see cref="FhirSubjectReference.Scheme"/> scheme and <see cref="FhirSubjectReference.PartyType"/> party
/// type), receipt or not, so the store refuses it rather than file the composition under another Patient, or under a
/// subject that kept the Patient's key but changed its scheme or party type after the checks (F163). A deletion
/// (<see cref="DeleteAsync"/>) pins the Patient it checked the EHR's link against, and once pinned it answers no problem
/// but its two standing refusals without reading the link again and finding exactly that Patient's: a problem that
/// follows a relink after the check (the same EHR_STATUS update making the EHR not modifiable, which planning refuses
/// before the store's atomic subject check can) is the relink refusal, never a problem a later run would plan afresh after.
/// </para>
/// <para>
/// Order (the FHIR sync job's commits and deletions, <see cref="CommitConversionAsync"/> with an instant and
/// <see cref="DeleteAsync"/>; <c>$commit</c> is not ordered): before an attempt plans an update or a deletion of the
/// associated composition, the composition's stored source version is read from its latest version's
/// <c>FEEDER_AUDIT</c> (<see cref="FhirSourceFeederAudit.SourceVersionOf"/>) and compared with the version being applied
/// (<see cref="FhirSourceVersion"/>: by instant then version id when both have an instant, else by version id when both
/// are integers). When the latest version is a deletion the sync job made, the stored source version is the deletion's
/// own, which <see cref="DeleteAsync"/> records in that version's commit audit description, atomically with the
/// deletion's receipt (<see cref="FhirSourceDeletionAudit"/>). The description is taken as the job's only with that
/// receipt: the receipt of the version it names must be committed by the contribution that made the deleted version, since
/// a composition API caller can write the same description naming any version and time. When it is any other deletion
/// (one made through the composition API, which records none, whatever its description), it is the
/// <c>FEEDER_AUDIT</c> of the version it deleted. A stored version that
/// is not older supersedes the version being applied: nothing is written and nothing is recorded, decided before any
/// check of the subject (a commit's EHR link, a deletion's Patient), which may have moved on with the newer version;
/// <see cref="IsSupersededAsync"/> answers the same question without committing. When the two cannot be
/// ordered, or the stored composition names no readable source version of the resource, the answer is
/// <see cref="OpenEhrProblem.VersionConflict"/> with <see cref="UnorderedSourceVersion"/> or
/// <see cref="NoStoredSourceVersion"/>, nothing written. Otherwise the write names the latest version it read as its
/// preceding version, which the store checks atomically with the write; a version committed after the read refuses the
/// write, and the replan reads and compares again. So a version older than a deletion the job applied never re-creates
/// the deleted composition, whether or not the walk holding the version also holds the deletion (a retry whose window was
/// shrunk can hold the one without the other). A deletion made through the composition API records no source version, so
/// a version newer than the version it deleted is applied after it.
/// </para>
/// <para>
/// Physical delete (<see cref="IPhysicalDelete"/>): a store that keeps tombstones refuses a source a purge erased, or a
/// new EHR for an erased Patient (<see cref="CommitResult.SourcePurged"/>), answered as
/// <see cref="OpenEhrProblem.AlreadyExists"/> with <see cref="ContributionCommitter.SourcePurgedMessage"/>, which names no
/// source; nothing is written and nothing is planned again. A deletion whose commit meets it answers it too, whatever it
/// pinned. A source without a version id gets no receipt but states its resource key
/// (<see cref="ContributionWrite.IngestedSource"/>), so the store checks it as well. A purge can also remove what an
/// attempt read before its commit: an EHR (with its subject link), a composition (with the associations naming it) or a
/// receipt (with its contribution). An attempt that finds one gone, by its own reads or by a typed refusal (the store's
/// <see cref="CommitResult.EhrNotFound"/> or <see cref="CommitResult.VersionedObjectNotFound"/>, or the planning's
/// <see cref="OpenEhrProblem.EhrNotFound"/> or <see cref="OpenEhrProblem.NotFound"/>), plans again from the receipt read,
/// within <see cref="MaxAttempts"/> (an association naming another EHR than the subject's is read again first, and only one
/// that still stands as read is refused as another EHR's: one a purge removed or a writer replaced is planned again); a
/// replay whose receipt went with the purge goes on as for a source without one (the receipt is read again after the
/// version it would return, so a contribution trimmed to one surviving composition is never replayed under the receipt
/// that went with the trim); and a
/// composition purged right after its commit is answered by the replan when the commit recorded a receipt (the source is
/// then erased, as a rule) and as <see cref="OpenEhrProblem.NotFound"/> with a fixed message when it did not, since
/// committing it again would re-create the erased data. None of these throws.
/// </para>
/// <para>
/// Storage: the concurrency guarantees above hold only when the store enforces both preconditions
/// (<see cref="ContributionWrite.ExpectedSubject"/> with <see cref="ContributionWrite.ExpectedSubjectLink"/>, and
/// <see cref="IngestionWrite.ExpectedAssociation"/>). When the unit of work the commit goes through does not declare
/// <see cref="IEnforcesSubjectLinkIdentity"/> (one that declares only <see cref="IEnforcesCommitPreconditions"/> compares
/// the subject key alone; the in-memory and SQL Server stores declare <see cref="IEnforcesSubjectLinkIdentity"/>), every
/// request is answered
/// <see cref="OpenEhrProblem.NotSupported"/> (501) with a fixed message before anything else: before the tenant and
/// <c>templateId</c> checks and the conversion, since no request could be committed safely, and with nothing read or
/// written.
/// </para>
/// <para>Holds no state beyond its dependencies, so it is as thread-safe as they are.</para>
/// </remarks>
internal sealed class FhirSourceCommitter(
    FhirIntegrationSettings settings,
    IFhirToOpenEhrTransformer transformer,
    TimeProvider timeProvider,
    ISubjectLinkStore subjectLinks,
    IIngestionStore ingestion,
    IContributionStore contributions,
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TemplateCatalog templates,
    ITenantCodeMembershipRegistry codeMemberships)
{
    /// <summary>The most times one source is planned and submitted.</summary>
    public const int MaxAttempts = 3;

    /// <summary>
    /// Why an ordered commit or deletion (the FHIR sync job's) is refused when the stored composition's FHIR source version
    /// and the one being applied cannot be ordered (no instant on one of them, and a version id that is not an integer).
    /// </summary>
    public const string UnorderedSourceVersion = "The stored composition's FHIR source version cannot be ordered against this one.";

    /// <summary>
    /// Why an ordered commit or deletion (the FHIR sync job's) is refused when the stored composition's <c>FEEDER_AUDIT</c>
    /// names no readable version of the resource (a composition another writer changed, for example).
    /// </summary>
    public const string NoStoredSourceVersion = "The stored composition names no FHIR source version of this resource to order this one against.";

    private const string PatientType = "Patient";
    private const string NotAdmitted = "The FHIR source was not admitted.";
    private const string NoSubject = "The FHIR source names no Patient subject.";
    private const string OtherServer = "The FHIR source's Patient belongs to another FHIR server.";
    private const string OtherEhr = "The FHIR resource is already associated with another EHR.";
    private const string OtherPatient = "The FHIR resource version was committed for another Patient.";
    private const string NotIdempotent = "The source has no logical id and version id, so this commit is not idempotent and no receipt was recorded.";
    private const string Contended = "Concurrent commits of the same FHIR resource or Patient kept conflicting with this one; retry the request.";
    private const string UnsafeStorage = "This server's storage cannot commit FHIR sources safely.";
    private const string NotPatientLink = "The EHR subject is not a FHIR Patient link.";
    private const string NotReplayable = "The committed FHIR resource version cannot be replayed.";
    private const string DeletedEhrRelinked = "The EHR associated with the deleted FHIR resource is not linked to the Patient its composition was committed for.";
    private const string DeletionOvertaken = "The composition associated with the deleted FHIR resource got a newer version after the deletion was planned.";
    private const string PurgedAfterCommit = "The committed composition was physically deleted before it could be read back.";

    private readonly FhirSourceConverter _converter = new(settings, transformer, timeProvider);
    private readonly ISubjectLinkStore _subjectLinks = subjectLinks ?? throw new ArgumentNullException(nameof(subjectLinks));
    private readonly IIngestionStore _ingestion = ingestion ?? throw new ArgumentNullException(nameof(ingestion));
    private readonly IContributionStore _contributions = contributions ?? throw new ArgumentNullException(nameof(contributions));
    private readonly IVersionedObjectStore _versionedObjects = versionedObjects ?? throw new ArgumentNullException(nameof(versionedObjects));
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);
    private readonly TemplateCatalog _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly TemplateGate _templateGate = new(templates, codeMemberships, options);

    /// <summary>
    /// Gets whether the unit of work the committer commits through declares <see cref="IEnforcesSubjectLinkIdentity"/>:
    /// the commit is safe only when the store enforces its association precondition and its whole subject-link
    /// precondition (the FHIR Patient link's key, scheme and party type, not only the key). When it does not, every
    /// commit and deletion is <see cref="OpenEhrProblem.NotSupported"/>.
    /// </summary>
    public bool StorageEnforcesPreconditions { get; } = unitOfWork is IEnforcesSubjectLinkIdentity;

    /// <summary>Converts and commits one FHIR source of <paramref name="tenantId"/>; see the remarks for the rules.</summary>
    /// <param name="tenantId">The tenant whose mappings convert and whose EHR is written.</param>
    /// <param name="body">The source as raw UTF-8 JSON, parsed only by the engine within its bounds.</param>
    /// <param name="fhirVersion">The FHIR release asserted for the body, passed to the engine unchanged.</param>
    /// <param name="templateId">The template to convert to; null or empty is <see cref="OpenEhrProblem.Invalid"/>.</param>
    /// <param name="cancellationToken">The token to cancel the commit.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<OpenEhrResult<CommitFhirView>> CommitAsync(
        TenantId tenantId, ReadOnlyMemory<byte> body, FhirVersion? fhirVersion, string templateId, CancellationToken cancellationToken)
    {
        if (!StorageEnforcesPreconditions)
        {
            return new OpenEhrProblem.NotSupported(UnsafeStorage);
        }

        OpenEhrResult<FhirConversion> converted = await ConvertAsync(tenantId, body, fhirVersion, templateId, cancellationToken)
            .ConfigureAwait(false);
        if (!converted.IsSuccess)
        {
            return converted.Problem;
        }

        // Without an instant the commit is not ordered, so the answer is never "superseded" (null).
        return await CommitConversionAsync(tenantId, converted.Value, identity: null, lastUpdated: null, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("An unordered commit was answered as superseded.");
    }

    /// <summary>
    /// Converts <paramref name="body"/> as <c>$toopenehr</c> does, without committing anything: the conversion step of
    /// <see cref="CommitAsync"/>, for a caller that inspects the engine's result before committing (the FHIR sync job).
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public Task<OpenEhrResult<FhirConversion>> ConvertAsync(
        TenantId tenantId, ReadOnlyMemory<byte> body, FhirVersion? fhirVersion, string templateId, CancellationToken cancellationToken) =>
        _converter.ConvertAsync(tenantId, body, fhirVersion, templateId, cancellationToken);

    /// <summary>
    /// Converts <paramref name="body"/> as <see cref="ConvertAsync(TenantId, ReadOnlyMemory{byte}, FhirVersion?, string, CancellationToken)"/>
    /// does, with <paramref name="engine"/>, the snapshot of the tenant's engine the caller holds (the FHIR sync job pins
    /// the one its run was admitted with), whatever the registry holds now.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public Task<OpenEhrResult<FhirConversion>> ConvertAsync(
        FhirConnectTenantEngine engine,
        TenantId tenantId,
        ReadOnlyMemory<byte> body,
        FhirVersion? fhirVersion,
        string templateId,
        CancellationToken cancellationToken) =>
        _converter.ConvertAsync(engine, tenantId, body, fhirVersion, templateId, cancellationToken);

    /// <summary>
    /// Commits <paramref name="conversion"/> as <see cref="CommitAsync"/> commits its own. With
    /// <paramref name="identity"/>, the receipt, association and <c>FEEDER_AUDIT</c> are of that source version rather
    /// than of the engine's root: the FHIR sync job converts a collection Bundle that holds the history entry's resource
    /// and its hydrated Patient, whose root (the Bundle) has no identity, and states the entry's identity, which it checked
    /// against the engine's root of the bare resource. Admission is still the converted source's.
    /// </summary>
    /// <param name="lastUpdated">
    /// The instant the FHIR sync job's history entry says the version was made (it requires an
    /// <paramref name="identity"/> with a logical id and a version id). With it the commit is ordered: before every attempt
    /// plans an update (the first, and each replan after a concurrent writer invalidated an attempt), the associated
    /// composition's stored source version is compared with this one (see the remarks), and when it is not older the
    /// answer is null with nothing written; the <c>FEEDER_AUDIT</c> records the instant. Null (<c>$commit</c>) orders
    /// nothing, and the answer is never null.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="lastUpdated"/> is given without an identity's logical id and version id.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<OpenEhrResult<CommitFhirView>?> CommitConversionAsync(
        TenantId tenantId,
        FhirConversion conversion,
        FhirSourceRoot? identity,
        DateTimeOffset? lastUpdated,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversion);
        if (lastUpdated is not null && identity is not { LogicalId.Length: > 0, VersionId.Length: > 0 })
        {
            throw new ArgumentException("An ordered commit needs the source version's logical id and version id.", nameof(identity));
        }

        if (!StorageEnforcesPreconditions)
        {
            return new OpenEhrProblem.NotSupported(UnsafeStorage);
        }

        FhirConnectResult<Composition> result = conversion.Result;
        if (!result.SourceAdmitted || result.Value is not { } composition || result.Issues.Any(IsRefusal))
        {
            return new OpenEhrProblem.Unprocessable(AdmissionErrors(result));
        }

        // An admitted source always has its root (FhirConnectResult.SourceAdmitted is defined by it).
        FhirSourceRoot root = identity ?? result.SourceRoot!;
        FhirIntegrationTenant tenant = conversion.Tenant;
        if (result.Subject is not { ResourceType: PatientType } patient)
        {
            return new OpenEhrProblem.Unprocessable([NoSubject]);
        }

        if (patient.AbsoluteBase is { } absoluteBase && !tenant.IsSourceRestBase(absoluteBase))
        {
            return new OpenEhrProblem.Unprocessable([OtherServer]);
        }

        string sourceBaseUrl = tenant.SourceBaseUrl;
        Prepare(composition, sourceBaseUrl, patient.LogicalId, root, lastUpdated);
        var source = new CommitSource(
            tenantId,
            _systemIds.GetSystemId(tenantId),
            new SubjectKey(sourceBaseUrl, patient.LogicalId),
            ReceiptKey(sourceBaseUrl, root),
            ResourceKey(sourceBaseUrl, root),
            lastUpdated is { } instant ? new FhirSourceVersion(root.VersionId!, instant) : null,
            composition,
            conversion);
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            (bool done, OpenEhrResult<CommitFhirView>? answer) = await TryCommitAsync(source, cancellationToken).ConfigureAwait(false);
            if (done)
            {
                return answer;
            }
        }

        return new OpenEhrProblem.AlreadyExists(Contended);
    }

    /// <summary>
    /// Whether the composition associated with <paramref name="version"/>'s resource already stores a source version that
    /// is not older than <paramref name="version"/> made at <paramref name="lastUpdated"/> (the remarks' order: its latest
    /// version's <c>FEEDER_AUDIT</c>, or the deletion's own source version for a deletion the sync job made), so an ordered
    /// commit of it would be superseded. False when there is no association, or when the stored source version is older,
    /// cannot be ordered against it or cannot be read (the commit then decides). Reads only the store: the FHIR sync job
    /// asks before it converts or reads anything from the source for the version (a hydration's Patient read) and before
    /// any refusal that depends on the version's subject, so a version a newer stored one supersedes is skipped rather
    /// than failed for a Patient or EHR that moved on with the newer version. A version stored after this answer is still
    /// ordered by the commit itself, atomically with its write.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<bool> IsSupersededAsync(
        TenantId tenantId, SourceVersionKey version, DateTimeOffset lastUpdated, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        SourceAssociation? association = await _ingestion.GetAssociationAsync(tenantId, version.Resource, cancellationToken).ConfigureAwait(false);
        if (association is null)
        {
            return false;
        }

        if (await GetLatestAsync(tenantId, association, cancellationToken).ConfigureAwait(false) is not { } latest)
        {
            return false;
        }

        var entry = new FhirSourceVersion(version.VersionId, lastUpdated);
        return await OrderAsync(tenantId, latest, version.Resource, entry, cancellationToken).ConfigureAwait(false) == StoredOrder.Superseded;
    }

    /// <summary>
    /// Applies the deletion of a FHIR resource that <paramref name="receipt"/>, the deletion's version, names (ruling 3,
    /// the FHIR sync job's delete mode): the composition associated with the resource gets a deleted version through the
    /// same planner and committer as a composition delete, committed with the deletion's receipt, the association
    /// unchanged and stated as its precondition (<see cref="IngestionWrite.ExpectedAssociation"/>), the FHIR Patient link
    /// of the Patient the composition was committed for stated as <see cref="ContributionWrite.ExpectedSubject"/> and
    /// <see cref="ContributionWrite.ExpectedSubjectLink"/>, and the deletion's source
    /// version (<paramref name="receipt"/>'s version made at <paramref name="lastUpdated"/>) as the deleted version's commit
    /// audit description (<see cref="FhirSourceDeletionAudit"/>, for the ordering in the remarks). A committed receipt is
    /// <see cref="FhirSourceDeletion.Replayed"/>; a resource without an association is
    /// <see cref="FhirSourceDeletion.NoAssociation"/> and one whose composition's latest version is already a deletion
    /// <see cref="FhirSourceDeletion.AlreadyDeleted"/>, both with nothing written (no receipt without a contribution).
    /// The Patient is the one the composition's latest version's <c>FEEDER_AUDIT</c> names
    /// (<see cref="FhirSourceFeederAudit.SubjectOf"/>), never the EHR's present link, and the associated EHR must be
    /// linked to exactly that Patient's FHIR Patient link (the rule <c>$commit</c> applies: scheme, party type, namespace
    /// the source base URL, id); otherwise, on any attempt, the answer is <see cref="OpenEhrProblem.Unprocessable"/> with
    /// one fixed message and nothing is written, so a deletion never follows an EHR relinked to another Patient. The
    /// Patient is pinned by the first attempt that plans: a later attempt (after the store refused one because a concurrent
    /// writer changed what it read) is refused the same way when the latest <c>FEEDER_AUDIT</c> or the EHR's link names
    /// anyone else, even when both now agree on that other Patient (a relink followed by a <c>$commit</c> for the new
    /// Patient), so a retry never deletes a composition committed for another Patient. That attempt pins the composition
    /// version it planned against too: a later attempt that still finds the pinned Patient but a newer latest version (a
    /// write the ordering below does not supersede the deletion by) is <see cref="OpenEhrProblem.NotLatest"/> with one fixed
    /// message and nothing written, so a retry never deletes a version the deletion was not planned against.
    /// The deletion is ordered (the remarks' rule) before every attempt plans, before the Patient checks: when the
    /// composition's stored source version is not older than the deletion's (<paramref name="receipt"/>'s version made at
    /// <paramref name="lastUpdated"/>), the answer is <see cref="FhirSourceDeletion.Superseded"/>, and when the two cannot
    /// be ordered or the stored one cannot be read, <see cref="OpenEhrProblem.VersionConflict"/> with
    /// <see cref="UnorderedSourceVersion"/> or <see cref="NoStoredSourceVersion"/>, nothing written either way. On a retry
    /// the pin is checked between the two: a deletion that is not superseded but whose latest version breaks the pin is
    /// refused for the relink or as overtaken (the refusals the caller keeps on its receipt) rather than for the order, so
    /// a write that both breaks the pin and hides the stored source version (a composition API update without a
    /// <c>FEEDER_AUDIT</c>) never leaves a later attempt free to plan afresh.
    /// With <paramref name="refusedBefore"/> (an earlier attempt, in this run or an earlier one, was refused for a relink
    /// or for being overtaken), a deletion those checks do not settle is never planned: the answer is
    /// <see cref="FhirSourceDeletion.Refused"/>, nothing written, so a refusal stands until a newer version supersedes the
    /// deletion, whatever the audit and the link have come to agree on since.
    /// Concurrency and storage as for <see cref="CommitAsync"/>: planned again at most <see cref="MaxAttempts"/> attempts,
    /// then <see cref="OpenEhrProblem.AlreadyExists"/>. Once an attempt has pinned the Patient, no answer that is neither a
    /// success nor one of the two refusals above (which stand) is returned unless the EHR's link has been re-read as exactly
    /// the pinned Patient's FHIR Patient link: a problem of the committer (the EHR made not modifiable by the same
    /// EHR_STATUS update that relinked it, after the link was checked and before planning read it again, say), a store
    /// result it maps, an ordering refusal on a retry, and running out of attempts. When the link is someone else's, or the
    /// store refused any attempt because the EHR was not linked to the Patient when it wrote
    /// (<see cref="CommitResult.SubjectLinkMismatch"/>, a link that moves away before every write and back before every
    /// replan, say), the answer is the relink refusal (<see cref="OpenEhrProblem.Unprocessable"/>) instead, so a problem a
    /// relink caused never leaves a later attempt to plan afresh against the new Patient.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<OpenEhrResult<FhirSourceDeletion>> DeleteAsync(
        TenantId tenantId, SourceVersionKey receipt, DateTimeOffset lastUpdated, bool refusedBefore, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (!StorageEnforcesPreconditions)
        {
            return new OpenEhrProblem.NotSupported(UnsafeStorage);
        }

        string systemId = _systemIds.GetSystemId(tenantId);
        var deletion = new FhirSourceVersion(receipt.VersionId, lastUpdated);
        DeletionPin? pinned = null;
        bool linkMismatched = false;
        OpenEhrResult<FhirSourceDeletion>? answer = null;
        for (int attempt = 0; attempt < MaxAttempts && answer is null; attempt++)
        {
            (answer, pinned, bool mismatched) = await TryDeleteAsync(
                    tenantId, systemId, receipt, deletion, refusedBefore, pinned, cancellationToken)
                .ConfigureAwait(false);
            linkMismatched |= mismatched;
        }

        // Every answer, running out of attempts included, is settled against the pin in one place, so no path that ends
        // after a Patient was pinned can leave a problem that does not stand without the link re-read as that Patient's.
        return await SettleAsync(tenantId, answer ?? new OpenEhrProblem.AlreadyExists(Contended), pinned, linkMismatched, cancellationToken)
            .ConfigureAwait(false);
    }

    // The answer of a deletion that pinned the Patient (pinned; null when no attempt got as far as pinning): a success, or a
    // refusal that stands (the relink or the overtaken refusal, which the sync job keeps on the receipt), is returned as
    // is. Any other problem (the committer's own, such as the EHR made not modifiable before planning read it again, a store
    // result it maps, an ordering refusal on a retry, or contention when the attempts ran out) does not stand, so a later
    // run would plan afresh against whatever Patient the audit and the link agree on by then. It is returned only when no
    // attempt's write was refused for the subject (linkMismatched) and the EHR's link, read now, is still exactly the
    // pinned Patient's FHIR Patient link (the check the deletion made before pinning); otherwise the EHR was relinked at
    // some point after the pin and the answer is the relink refusal, so the problem a relink caused never hides it.
    private async Task<OpenEhrResult<FhirSourceDeletion>> SettleAsync(
        TenantId tenantId, OpenEhrResult<FhirSourceDeletion> answer, DeletionPin? pinned, bool linkMismatched, CancellationToken cancellationToken)
    {
        // An erased source is terminal whatever the pin: no later run plans it again.
        if (answer.IsSuccess || pinned is null || IsStandingRefusal(answer.Problem)
            || answer.Problem is OpenEhrProblem.AlreadyExists { Message: ContributionCommitter.SourcePurgedMessage })
        {
            return answer;
        }

        // An EHR physically deleted since the pin (null) cannot have been relinked to anyone, and nothing of it is left to
        // plan against.
        return !linkMismatched && await IsLinkedToPatientAsync(tenantId, pinned.EhrId, pinned.Patient, cancellationToken).ConfigureAwait(false) != false
            ? answer
            : new OpenEhrProblem.Unprocessable([DeletedEhrRelinked]);
    }

    private static bool IsStandingRefusal(OpenEhrProblem problem) =>
        problem is OpenEhrProblem.Unprocessable { Errors: [DeletedEhrRelinked] } or OpenEhrProblem.NotLatest { Message: DeletionOvertaken };

    private static bool IsRefusal(FhirConnectIssue issue) =>
        issue.Severity is FhirConnectIssueSeverity.Fatal or FhirConnectIssueSeverity.Error;

    private static List<string> AdmissionErrors(FhirConnectResult<Composition> result)
    {
        List<string> errors = [];
        if (!result.SourceAdmitted)
        {
            errors.Add(NotAdmitted);
        }

        // No composition always comes with a fatal issue (FhirConnectResult's invariant), which is listed. Severity,
        // category and engine code only (the code only when it is one of the engine's fixed codes, as in the Parameters):
        // see the remarks for why the path, pointer and message are not repeated.
        errors.AddRange(result.Issues.Where(IsRefusal).Select(RefusalError));
        return errors;
    }

    private static string RefusalError(FhirConnectIssue issue)
    {
        string kind = issue.Severity == FhirConnectIssueSeverity.Fatal ? "a fatal" : "an error";
        string category = FhirConnectParametersJson.CategoryCode(issue.Category);
        return FhirConnectParametersJson.IsEngineIssueCode(issue.Code)
            ? $"The conversion reported {kind} {category} issue ({issue.Code})."
            : $"The conversion reported {kind} {category} issue.";
    }

    // The engine's uid, if any, is dropped: the committer assigns the version uid, and an update's content must otherwise
    // name the object being updated.
    private static void Prepare(Composition composition, string sourceBaseUrl, string patient, FhirSourceRoot root, DateTimeOffset? lastUpdated)
    {
        FhirSubjectReference.LinkEntries(composition, sourceBaseUrl, patient);
        composition.Uid = null;
        if (root is { LogicalId.Length: > 0 })
        {
            composition.FeederAudit = FhirSourceFeederAudit.Create(sourceBaseUrl, root.ResourceType, root.LogicalId, root.VersionId, patient, lastUpdated);
        }
    }

    private static SourceVersionKey? ReceiptKey(string sourceBaseUrl, FhirSourceRoot root) =>
        ResourceKey(sourceBaseUrl, root) is { } resource && root.VersionId is { Length: > 0 } versionId
            ? new SourceVersionKey(resource, versionId)
            : null;

    // The source resource whatever its version id: a source without one gets no receipt, but is still checked against the
    // tombstones by this key (ContributionWrite.IngestedSource).
    private static SourceResourceKey? ResourceKey(string sourceBaseUrl, FhirSourceRoot root) =>
        root is { LogicalId.Length: > 0 } ? new SourceResourceKey(sourceBaseUrl, root.ResourceType, root.LogicalId) : null;

    private static VersionPlan NewEhrStatus(SubjectKey subject)
    {
        EhrStatus status = EhrStatusRules.CreateDefault();
        status.Subject = FhirSubjectReference.ForPatient(subject.Namespace, subject.Id);

        // A status built here from a validated subject always plans.
        return VersionPlan.NewEhrStatus(status, AuditInput.Empty).Value;
    }

    /// <summary>
    /// Plans and submits the commit once, from the receipt read on. Done with the answer; done without one when the commit
    /// is ordered and the stored composition's source version is not older (superseded); or not done when a concurrent
    /// writer invalidated what this attempt read, so the caller plans again.
    /// </summary>
    private async Task<(bool Done, OpenEhrResult<CommitFhirView>? Answer)> TryCommitAsync(CommitSource source, CancellationToken cancellationToken)
    {
        SourceAssociation? association = null;
        if (source.Receipt is { } receipt)
        {
            if (await ReplayAsync(source, receipt, cancellationToken).ConfigureAwait(false) is { } replay)
            {
                return (true, replay);
            }

            association = await _ingestion.GetAssociationAsync(source.TenantId, receipt.Resource, cancellationToken).ConfigureAwait(false);
        }

        // The update follows the latest version read here, which the store checks atomically with the write: a version
        // committed since then refuses the write and the replan orders this one against it. An ordered commit (the sync
        // job's) reads it and is ordered before the subject checks: a version a stored one supersedes is not this commit's
        // to refuse for its Patient or EHR (they can have moved on with the newer version, a relink followed by a $commit
        // for the new Patient). An unordered one ($commit) reads it after them, right before it plans, so a version
        // committed during the subject checks is the one it follows rather than a stale one, and a refused one reads none.
        VersionRecord? latest = null;
        if (association is not null && source.Ordered is { } entry)
        {
            latest = await GetLatestAsync(source.TenantId, association, cancellationToken).ConfigureAwait(false);
            if (latest is null)
            {
                return (false, null);
            }

            StoredOrder order = await OrderAsync(source.TenantId, latest, source.Receipt!.Resource, entry, cancellationToken).ConfigureAwait(false);
            if (order == StoredOrder.Superseded)
            {
                return (true, null);
            }

            if (order != StoredOrder.Older)
            {
                return (true, OrderRefusal(latest, order));
            }
        }

        Guid? linkedEhr = await _subjectLinks.FindEhrIdAsync(source.TenantId, source.Subject, cancellationToken).ConfigureAwait(false);
        if (linkedEhr is { } found)
        {
            switch (await IsPatientLinkAsync(source.TenantId, found, cancellationToken).ConfigureAwait(false))
            {
                case null:
                    return (false, null);
                case false:
                    return (true, new OpenEhrProblem.Unprocessable([NotPatientLink]));
            }
        }

        if (association is not null && association.EhrId != linkedEhr)
        {
            // A genuine mismatch only when the association still stands as read: one a purge removed (or a writer
            // replaced) since the read is stale, and the next attempt reads what is there now.
            SourceAssociation? current = await _ingestion.GetAssociationAsync(source.TenantId, association.Key, cancellationToken).ConfigureAwait(false);
            if (current != association)
            {
                return (false, null);
            }

            return (true, new OpenEhrProblem.Unprocessable([OtherEhr]));
        }

        if (association is not null && latest is null)
        {
            latest = await GetLatestAsync(source.TenantId, association, cancellationToken).ConfigureAwait(false);
            if (latest is null)
            {
                return (false, null);
            }
        }

        OpenEhrResult<VersionPlan> planned = association is null
            ? VersionPlan.NewComposition(source.Composition, AuditInput.Empty)
            : VersionPlan.CompositionUpdate(association.VersionedObjectUid, latest!.Uid, source.Composition, AuditInput.Empty);
        if (!planned.IsSuccess)
        {
            return (true, planned.Problem);
        }

        VersionPlan plan = planned.Value;
        TemplateCheck check = await _templateGate.CheckAsync(source.TenantId, source.SystemId, [plan], label: null, cancellationToken).ConfigureAwait(false);
        if (check.Findings.Count > 0)
        {
            return (true, new OpenEhrProblem.Unprocessable(check.Findings));
        }

        Guid ehrId = linkedEhr ?? Guid.NewGuid();
        IngestionWrite? write = source.Receipt is { } key
            ? new IngestionWrite(key, new SourceAssociation(key.Resource, ehrId, association?.VersionedObjectUid ?? plan.NewObjectUid), checkpoint: null)
            {
                ExpectedAssociation = new AssociationPrecondition(association),
            }
            : null;
        OpenEhrResult<ContributionAttempt> attempted = await _committer
            .CommitIngestionAsync(
                source.TenantId,
                source.SystemId,
                ehrId,
                FhirSubjectReference.PatientLink(source.Subject),
                linkedEhr is null ? NewEhrStatus(source.Subject) : null,
                plan,
                write,
                check.Revisions,
                write is null ? source.Resource : null,
                cancellationToken)
            .ConfigureAwait(false);
        if (!attempted.IsSuccess)
        {
            // The committer's own reads found a version of the associated composition committed since this attempt's read,
            // or the EHR or the composition physically deleted since (the replan reads the purge's outcome).
            if (attempted.Problem is OpenEhrProblem.VersionConflict or OpenEhrProblem.EhrNotFound or OpenEhrProblem.NotFound)
            {
                return (false, null);
            }

            return (true, attempted.Problem);
        }

        switch (attempted.Value.Result)
        {
            case CommitResult.Committed:
                VersionWrite committed = attempted.Value.Writes.Single(w => w.Kind == VersionedObjectKind.Composition);
                if (await ReadCompositionAsync(source.TenantId, ehrId, committed.Uid, cancellationToken).ConfigureAwait(false) is not { } stored)
                {
                    // Physically deleted right after the commit. With a receipt the replan answers what the purge left
                    // (the source erased, as a rule); without one, committing again would re-create the erased data.
                    if (write is not null)
                    {
                        return (false, null);
                    }

                    return (true, new OpenEhrProblem.NotFound(PurgedAfterCommit));
                }

                return (true, View(
                    source,
                    ehrId,
                    committed.Uid,
                    stored,
                    association is null ? CommitFhirOutcome.Created : CommitFhirOutcome.Updated,
                    receiptRecorded: write is not null));
            case CommitResult.ReceiptAlreadyCommitted:
                // Null when a physical delete removed the receipt since the store reported it: the replan reads that.
                return await ReplayAsync(source, source.Receipt!, cancellationToken).ConfigureAwait(false) is { } replay
                    ? (true, replay)
                    : (false, null);
            case CommitResult.AssociationConflict or CommitResult.SubjectAlreadyLinked or CommitResult.SubjectLinkMismatch or CommitResult.VersionConflict:
                return (false, null);
            case CommitResult.EhrNotFound or CommitResult.VersionedObjectNotFound:
                // The EHR or the associated composition was physically deleted since this attempt's reads.
                return (false, null);
            case CommitResult.TemplateChanged changed:
                // The template was replaced or deleted after this attempt's check: the replan reads it from the store and
                // validates against it again.
                _templates.Evict(source.TenantId, changed.TemplateId);
                return (false, null);
            case var other:
                return (true, ContributionCommitter.Map(other).Problem);
        }
    }

    // An association names a composition of its EHR; its latest version (even a deletion) is the one an update or a
    // deletion follows. Null when a physical delete removed the composition after the association was read (the purge
    // removes the associations naming it with it), so the caller plans again and reads what the purge left.
    private Task<VersionRecord?> GetLatestAsync(TenantId tenantId, SourceAssociation association, CancellationToken cancellationToken) =>
        _versionedObjects.GetLatestVersionAsync(tenantId, association.EhrId, association.VersionedObjectUid, cancellationToken);

    // Orders entry, a version of resource, against what the associated composition stores: its latest version's
    // FEEDER_AUDIT; when the latest version is a deletion the sync job made (JobDeletionAsync), the deletion's own source
    // version, which its commit audit records (FhirSourceDeletionAudit); and when it is any other deletion (one made
    // through the composition API, which records no source version), the FEEDER_AUDIT of the version it deleted.
    private async Task<StoredOrder> OrderAsync(
        TenantId tenantId, VersionRecord latest, SourceResourceKey resource, FhirSourceVersion entry, CancellationToken cancellationToken)
    {
        if (latest.IsDeleted && await JobDeletionAsync(tenantId, latest, resource, cancellationToken).ConfigureAwait(false) is { } deletion)
        {
            return Order(deletion, entry);
        }

        VersionRecord? stored = latest;
        if (latest.IsDeleted)
        {
            stored = latest.PrecedingVersionUid is { } deleted
                ? await _versionedObjects.GetVersionAsync(tenantId, latest.EhrId, deleted, cancellationToken).ConfigureAwait(false)
                : null;
        }

        return stored?.Data is Composition composition && FhirSourceFeederAudit.SourceVersionOf(composition, resource) is { } version
            ? Order(version, entry)
            : StoredOrder.Unknown;
    }

    private static StoredOrder Order(FhirSourceVersion stored, FhirSourceVersion entry) => stored.IsOlderThan(entry) switch
    {
        true => StoredOrder.Older,
        false => StoredOrder.Superseded,
        null => StoredOrder.Unordered,
    };

    // The source version of deleted, a deleted version of resource's composition, when the sync job made that deletion;
    // otherwise null. Its commit audit description must be the job's form (FhirSourceDeletionAudit), and the receipt of
    // the version the form names must be committed by the contribution that made deleted: DeleteAsync writes the two in
    // one commit. The description alone proves nothing, since a composition API caller can write the same text naming any
    // version and time; the receipt's contribution can only be the job's.
    private async Task<FhirSourceVersion?> JobDeletionAsync(
        TenantId tenantId, VersionRecord deleted, SourceResourceKey resource, CancellationToken cancellationToken)
    {
        if (FhirSourceDeletionAudit.SourceVersionOf(deleted.CommitAudit, resource) is not { } deletion)
        {
            return null;
        }

        SourceReceipt? receipt = await _ingestion
            .GetReceiptAsync(tenantId, new SourceVersionKey(resource, deletion.VersionId), cancellationToken)
            .ConfigureAwait(false);
        return receipt is { State: ReceiptState.Committed, ContributionUid: { } contribution } && contribution == deleted.ContributionUid
            ? deletion
            : null;
    }

    private static OpenEhrProblem OrderRefusal(VersionRecord latest, StoredOrder order) =>
        new OpenEhrProblem.VersionConflict(latest.Uid, order == StoredOrder.Unknown ? NoStoredSourceVersion : UnorderedSourceVersion);

    /// <summary>
    /// Plans and submits a deletion once, from the receipt read on. Returns the answer, or null when a concurrent writer
    /// invalidated what this attempt read, so the caller plans again; with the Patient and composition version pinned for
    /// the next attempt (<paramref name="pinned"/>, or the ones this attempt planned against when none were pinned yet), and
    /// whether the store refused this attempt's write because the EHR was not linked to that Patient.
    /// </summary>
    private async Task<(OpenEhrResult<FhirSourceDeletion>? Answer, DeletionPin? Pinned, bool LinkMismatched)> TryDeleteAsync(
        TenantId tenantId,
        string systemId,
        SourceVersionKey receipt,
        FhirSourceVersion deletion,
        bool refusedBefore,
        DeletionPin? pinned,
        CancellationToken cancellationToken)
    {
        if (await _ingestion.GetReceiptAsync(tenantId, receipt, cancellationToken).ConfigureAwait(false) is { State: ReceiptState.Committed })
        {
            return (FhirSourceDeletion.Replayed, pinned, false);
        }

        SourceAssociation? association = await _ingestion.GetAssociationAsync(tenantId, receipt.Resource, cancellationToken).ConfigureAwait(false);
        if (association is null)
        {
            return (FhirSourceDeletion.NoAssociation, pinned, false);
        }

        VersionRecord? latest = await GetLatestAsync(tenantId, association, cancellationToken).ConfigureAwait(false);
        if (latest is null)
        {
            return (null, pinned, false);
        }

        if (latest.IsDeleted)
        {
            return (FhirSourceDeletion.AlreadyDeleted, pinned, false);
        }

        // Ordered before the Patient checks: a composition whose stored source version is not older than the deletion (a
        // newer version $commit committed, whatever Patient it is for) is not this deletion's to delete or refuse.
        StoredOrder order = await OrderAsync(tenantId, latest, receipt.Resource, deletion, cancellationToken).ConfigureAwait(false);
        if (order == StoredOrder.Superseded)
        {
            return (FhirSourceDeletion.Superseded, pinned, false);
        }

        // A retry checks its pin before any ordering refusal: the pin's refusals stand on the receipt (the sync job keeps
        // them in every later run), an ordering refusal does not, so a retry that found both and answered the ordering
        // refusal would leave a later run to plan afresh against whatever Patient and version the store holds by then.
        if (pinned is not null && PinRefusal(latest, pinned, receipt.Resource.SourceEndpoint) is { } broken)
        {
            return (broken, pinned, false);
        }

        if (order != StoredOrder.Older)
        {
            return (OrderRefusal(latest, order), pinned, false);
        }

        // A refusal recorded by an earlier attempt stands: planning afresh would pin whatever Patient and version the store
        // holds now, which is exactly what that refusal protected.
        if (refusedBefore)
        {
            return (FhirSourceDeletion.Refused, pinned, false);
        }

        // The Patient the deletion applies to is the one the composition was committed for (its FEEDER_AUDIT), never the
        // EHR's present link: the EHR must still be linked to exactly that Patient, which the commit states as its
        // precondition. An EHR relinked to anyone else, seen on any attempt, is refused rather than adopted. On a retry
        // the pin check above has already held the audit's Patient and the composition version to the first attempt's.
        if (latest.Data is not Composition composition
            || FhirSourceFeederAudit.SubjectOf(composition, receipt.Resource.SourceEndpoint) is not { } subject)
        {
            return (new OpenEhrProblem.Unprocessable([DeletedEhrRelinked]), pinned, false);
        }

        switch (await IsLinkedToPatientAsync(tenantId, association.EhrId, subject, cancellationToken).ConfigureAwait(false))
        {
            case null:
                // The EHR was physically deleted since the association was read: the next attempt reads what is left.
                return (null, pinned, false);
            case false:
                return (new OpenEhrProblem.Unprocessable([DeletedEhrRelinked]), pinned, false);
        }

        DeletionPin pin = pinned ?? new DeletionPin(association.EhrId, subject, latest.Uid);

        // The deleted version's commit audit records the deletion's own source version, written with its receipt, so a
        // later version of the resource is ordered against the deletion even when its walk does not hold it. A delete
        // planned from a stored version uid with this valid description always plans.
        VersionPlan plan = VersionPlan
            .CompositionDelete(latest.Uid, new AuditInput(Description: FhirSourceDeletionAudit.Description(receipt.Resource, deletion)))
            .Value;
        var write = new IngestionWrite(receipt, association, checkpoint: null) { ExpectedAssociation = new AssociationPrecondition(association) };
        OpenEhrResult<ContributionAttempt> attempted = await _committer
            .CommitIngestionAsync(
                tenantId, systemId, association.EhrId, FhirSubjectReference.PatientLink(subject), newEhrStatus: null, plan, write, expectedTemplates: null, ingestedSource: null, cancellationToken)
            .ConfigureAwait(false);
        if (!attempted.IsSuccess)
        {
            // The committer's own read of the composition found a version committed since this attempt's read: a newer
            // version (NotLatest), or a deletion (Invalid, already deleted); or the EHR or the composition physically
            // deleted since (EhrNotFound, NotFound). The next attempt reads it.
            if (attempted.Problem is OpenEhrProblem.NotLatest or OpenEhrProblem.Invalid or OpenEhrProblem.EhrNotFound or OpenEhrProblem.NotFound)
            {
                return (null, pin, false);
            }

            return (attempted.Problem, pin, false);
        }

        switch (attempted.Value.Result)
        {
            case CommitResult.Committed:
                return (FhirSourceDeletion.Deleted, pin, false);
            case CommitResult.ReceiptAlreadyCommitted:
                return (FhirSourceDeletion.Replayed, pin, false);
            case CommitResult.SubjectLinkMismatch:
                return (null, pin, true);
            case CommitResult.AssociationConflict or CommitResult.NotLatest or CommitResult.AlreadyDeleted
                or CommitResult.EhrNotFound or CommitResult.VersionedObjectNotFound:
                return (null, pin, false);
            case var other:
                return (ContributionCommitter.Map(other).Problem, pin, false);
        }
    }

    // Why a retry may not follow latest, the associated composition's latest version (not a deletion), when pinned is what
    // the first attempt planned against; null when it may. A Patient other than the pinned one in the latest FEEDER_AUDIT
    // (or none) is the relink refusal, even when a concurrent writer has since made the audit and the EHR's link agree on
    // it; the pinned Patient on another version (a write the ordering does not supersede the deletion by, or one whose
    // source version cannot be read or ordered) is the overtaken refusal, so a retry never deletes a version the deletion
    // was not planned against. The Patient is checked first: a relink followed by a $commit for the new Patient changes both.
    private static OpenEhrProblem? PinRefusal(VersionRecord latest, DeletionPin pinned, string sourceEndpoint)
    {
        if (latest.Data is not Composition composition || FhirSourceFeederAudit.SubjectOf(composition, sourceEndpoint) != pinned.Patient)
        {
            return new OpenEhrProblem.Unprocessable([DeletedEhrRelinked]);
        }

        return string.Equals(latest.Uid.Value, pinned.Version.Value, StringComparison.Ordinal)
            ? null
            : new OpenEhrProblem.NotLatest(latest.Uid, DeletionOvertaken);
    }

    // Whether the EHR ehrId is linked to exactly the FHIR Patient link of patient: a FHIR Patient link
    // (FhirSubjectReference.IsPatientLink: scheme and party type) whose key is patient's (namespace and id), as $commit
    // requires of the EHR it commits to; null when the EHR was physically deleted since the caller read its id.
    private async Task<bool?> IsLinkedToPatientAsync(TenantId tenantId, Guid ehrId, SubjectKey patient, CancellationToken cancellationToken)
    {
        if (await CurrentStatusAsync(tenantId, ehrId, cancellationToken).ConfigureAwait(false) is not { } ehrStatus)
        {
            return null;
        }

        return FhirSubjectReference.IsPatientLink(ehrStatus.Subject)
            && SubjectKey.TryFromEhrStatus(ehrStatus, out SubjectKey? linked)
            && linked == patient;
    }

    // A committed receipt and its association are written in one commit, and its contribution holds exactly one
    // COMPOSITION version, the one that commit made, whose feeder audit names the Patient it was committed for
    // (FhirSourceFeederAudit). The receipt's contribution, not the resource's present association (which a later writer
    // can move), is the durable target. A replay needs both: the contribution is in the EHR now linked to this request's
    // Patient (contribution uids are unique in the tenant), and its composition was committed for that Patient. The
    // first alone is not enough, since an EHR relinked to another subject keeps its contributions; the second alone is
    // not, since the EHR may no longer be that Patient's. Otherwise nothing of it is returned.
    private async Task<OpenEhrResult<CommitFhirView>?> ReplayAsync(CommitSource source, SourceVersionKey receipt, CancellationToken cancellationToken)
    {
        SourceReceipt? stored = await _ingestion.GetReceiptAsync(source.TenantId, receipt, cancellationToken).ConfigureAwait(false);
        if (stored is not { State: ReceiptState.Committed, ContributionUid: { } contributionUid })
        {
            return null;
        }

        Guid? linkedEhr = await _subjectLinks.FindEhrIdAsync(source.TenantId, source.Subject, cancellationToken).ConfigureAwait(false);
        if (linkedEhr is { } found)
        {
            switch (await IsPatientLinkAsync(source.TenantId, found, cancellationToken).ConfigureAwait(false))
            {
                case null:
                    // Physically deleted since the link was read: the Patient has no EHR now.
                    linkedEhr = null;
                    break;
                case false:
                    return new OpenEhrProblem.Unprocessable([NotPatientLink]);
            }
        }

        // From here on, what is missing may be what a physical delete removed since the receipt was read, which removes
        // the receipt with its contribution: then there is nothing to replay (null), and the caller goes on as for a
        // source without a receipt; otherwise the answer stands.
        ContributionRecord? contribution = linkedEhr is { } ehrId
            ? await _contributions.GetAsync(source.TenantId, ehrId, contributionUid, cancellationToken).ConfigureAwait(false)
            : null;
        if (contribution is null)
        {
            if (!await IsCommittedAsync(source.TenantId, receipt, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return new OpenEhrProblem.Unprocessable([OtherPatient]);
        }

        // $commit's own receipts hold exactly one COMPOSITION version with content; a receipt another writer recorded with a
        // contribution shaped otherwise (more or fewer compositions, or a deletion) names no version to replay, so it is a
        // fixed conflict rather than a guess at one of them. A purge that removed the composition trims its version from a
        // contribution it shared with the EHR's creation, so the shape is read again against the receipt too.
        if (contribution.Versions.Where(v => v.Kind == VersionedObjectKind.Composition).ToList() is not [{ Uid: var version }]
            || await _versionedObjects.GetVersionAsync(source.TenantId, contribution.EhrId, version, cancellationToken).ConfigureAwait(false)
                is not { Data: Composition composition })
        {
            if (!await IsCommittedAsync(source.TenantId, receipt, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return new OpenEhrProblem.AlreadyExists(NotReplayable);
        }

        // The receipt, the contribution and the version were read separately, so a purge in between can have trimmed
        // the contribution to a version the receipt never named alone (it held two compositions, one purged), removing
        // the receipt with the trim. A purge removes every committed receipt whose contribution it touches, and a
        // receipt a purge removed can never be recorded again (the purge digests its source version and the store
        // refuses it, see IPhysicalDelete), so the same receipt still committed to the same contribution means no purge
        // touched that contribution since it was read; otherwise the candidate is discarded and the caller goes on as
        // for a source without a receipt, where the store refuses an erased version.
        if (!await IsCommittedToAsync(source.TenantId, receipt, contributionUid, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (!FhirSourceFeederAudit.IsForSubject(composition, source.Subject))
        {
            return new OpenEhrProblem.Unprocessable([OtherPatient]);
        }

        return View(source, contribution.EhrId, version, composition, CommitFhirOutcome.Replayed, receiptRecorded: true);
    }

    // The subject link matches the subject key alone (namespace and id value); the EHR is this Patient's only when its
    // subject is also a FHIR Patient link (FhirSubjectReference.IsPatientLink). The store's subject precondition compares
    // the key alone too, so an EHR_STATUS update that keeps the key but changes the scheme or type between this read and
    // the commit is not caught (C-DOMAIN@1 has no precondition for it).
    // Null when the EHR was physically deleted since its id was read.
    private async Task<bool?> IsPatientLinkAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken) =>
        await CurrentStatusAsync(tenantId, ehrId, cancellationToken).ConfigureAwait(false) is { } status
            ? FhirSubjectReference.IsPatientLink(status.Subject)
            : null;

    // The latest EHR_STATUS of the EHR ehrId, or null when the EHR is gone: a subject link or an association names an EHR
    // of the tenant, but a physical delete may remove the EHR (with its links, associations and status) after the caller
    // read its id. Every EHR has a status, so a status that is not one is an inconsistent store and throws.
    private async Task<EhrStatus?> CurrentStatusAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken)
    {
        if (await _ehrs.GetAsync(tenantId, ehrId, cancellationToken).ConfigureAwait(false) is not { } ehr)
        {
            return null;
        }

        VersionRecord? status = await _versionedObjects
            .GetLatestVersionAsync(tenantId, ehrId, ehr.EhrStatusUid, cancellationToken)
            .ConfigureAwait(false);
        return status is null
            ? null
            : status.Data as EhrStatus ?? throw new InvalidOperationException("An EHR's latest EHR_STATUS version has no EHR_STATUS content.");
    }

    private async Task<bool> IsCommittedAsync(TenantId tenantId, SourceVersionKey receipt, CancellationToken cancellationToken) =>
        await _ingestion.GetReceiptAsync(tenantId, receipt, cancellationToken).ConfigureAwait(false) is { State: ReceiptState.Committed };

    private async Task<bool> IsCommittedToAsync(TenantId tenantId, SourceVersionKey receipt, Guid contributionUid, CancellationToken cancellationToken) =>
        await _ingestion.GetReceiptAsync(tenantId, receipt, cancellationToken).ConfigureAwait(false)
            is { State: ReceiptState.Committed, ContributionUid: { } committed } && committed == contributionUid;

    // The composition is the persisted version read back, so the response carries what is stored. The version is one this
    // commit made, a create or an update, so it has content; null when a physical delete removed it right after the commit.
    private async Task<Composition?> ReadCompositionAsync(TenantId tenantId, Guid ehrId, ObjectVersionId version, CancellationToken cancellationToken)
    {
        VersionRecord? persisted = await _versionedObjects
            .GetVersionAsync(tenantId, ehrId, version, cancellationToken)
            .ConfigureAwait(false);
        return persisted is null
            ? null
            : persisted.Data as Composition ?? throw new InvalidOperationException("A committed composition version has no composition content.");
    }

    private static CommitFhirView View(
        CommitSource source, Guid ehrId, ObjectVersionId version, Composition composition, CommitFhirOutcome outcome, bool receiptRecorded) =>
        new(
            ehrId,
            version,
            composition,
            outcome,
            receiptRecorded,
            source.Conversion.Result.Fidelity,
            source.Conversion.Result.Issues,
            receiptRecorded ? [] : [NotIdempotent]);

    /// <summary>
    /// What every attempt of one source commits; <see cref="Resource"/> is the source resource when the root has a logical
    /// id (with or without a <see cref="Receipt"/>), and <see cref="Ordered"/> the version an ordered commit applies.
    /// </summary>
    private sealed record CommitSource(
        TenantId TenantId,
        string SystemId,
        SubjectKey Subject,
        SourceVersionKey? Receipt,
        SourceResourceKey? Resource,
        FhirSourceVersion? Ordered,
        Composition Composition,
        FhirConversion Conversion);

    /// <summary>How the stored composition's source version orders against the version being applied.</summary>
    private enum StoredOrder
    {
        /// <summary>The stored version is older: the version being applied may follow it.</summary>
        Older,

        /// <summary>The stored version is the same or newer: the version being applied is superseded.</summary>
        Superseded,

        /// <summary>The two cannot be ordered.</summary>
        Unordered,

        /// <summary>The stored composition names no readable source version of the resource.</summary>
        Unknown,
    }

    /// <summary>
    /// What the first attempt of a deletion that planned pinned for every retry: the EHR it was planned in, the Patient the
    /// composition was committed for (whose FHIR Patient link that EHR had then) and the composition version the deletion
    /// was planned against.
    /// </summary>
    private sealed record DeletionPin(Guid EhrId, SubjectKey Patient, ObjectVersionId Version);
}
