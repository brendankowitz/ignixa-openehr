// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Why a request failed (C-API@1). The Api maps each case to an HTTP status, plus headers and the
/// <c>{message, code, errors[]}</c> body (with an optional feature name for <see cref="AqlUnsupported"/>). The hierarchy
/// is closed: only the nested records derive from it. Messages name
/// the field and the rule that failed, never a value the client submitted.
/// </summary>
/// <remarks>
/// <para>
/// The status depends on the endpoint as well as the case, because the same store outcome means different things to a
/// request with an <c>If-Match</c> precondition and to one without. Endpoints are relative to the tenant's openEHR base,
/// except the FHIR Connect operations (<c>$toopenehr</c>, <c>$commit</c>, <c>$tofhir</c>), which are relative to
/// <c>/tenant/{tenantId}/fhir-connect</c>, and the FHIR Connect reload, whose admin route is the Api's.
/// Each row lists every case its handler can return on a consistent store; a case not listed for an endpoint cannot occur
/// there. Every write of an EHR, EHR_STATUS, composition or contribution (a FHIR <c>$commit</c> included) can also meet a
/// collision of a server-generated uid (EHR id, versioned object uid, contribution uid) with an existing one, which is
/// <see cref="AlreadyExists"/>: 409 like the collisions the rows name. The requests that can return
/// <see cref="NotSupported"/> are the AQL endpoints (ad-hoc and stored), the stored query definition endpoints, the item
/// tag endpoints, the DIRECTORY endpoints, the template replacement and deletion (<c>ReplaceTemplateCommand</c>, <c>DeleteTemplateCommand</c>), the
/// physical deletes (<c>PurgeEhrCommand</c>, <c>PurgeCompositionCommand</c>), the
/// FHIR Connect operations (<c>$toopenehr</c>, <c>$commit</c>, <c>$tofhir</c> and the reload), the FHIR
/// failed-receipts listing (<c>ListFailedFhirReceiptsQuery</c>) and the FHIR sync job's run
/// (<c>RunFhirSyncCommand</c>); the last two are not rows here (their outcomes are in the README's FHIR sync sections),
/// and no other request returns it (the template upload never does, whatever the storage). Only the AQL endpoints (ad-hoc
/// and stored) return <see cref="ServiceUnavailable"/> and <see cref="QueryTimeout"/>.
/// The composition and contribution writes, and FHIR <c>$commit</c>, validate each COMPOSITION against its template
/// outside the store's transaction and state the revisions they validated against; a template replaced or deleted
/// between the check and the commit makes the commit check again, once for the composition and contribution routes
/// (a second change is <see cref="AlreadyExists"/>, 409, "The composition's template changed while it was being committed;
/// retry the request.", and a template the COMPOSITION no longer conforms to is the ordinary 422) and within its attempts
/// for <c>$commit</c> (its contention 409 once they are spent).
/// The <c>versioned_composition</c> routes always carry the versioned object uid, so
/// the queries' "a versioned composition is identified by its uid" <see cref="Invalid"/> cannot occur there.
/// </para>
/// <para>
/// A write is answered in phases, and the first phase that fails decides the answer. (a) Planning: a contribution and
/// the composition routes read nothing from the store while planning; the EHR_STATUS route reads its EHR before planning
/// and uses the stored status uid to check the content uid, so that lookup always happens and can turn a 422 into a 400.
/// A failed plan skips the template check in (b2) and the post-plan checks in (c). Planning reports the errors it detects, not
/// necessarily every error in the input: an empty contribution is rejected before its audit and uids are examined, and
/// a contribution version whose change type is invalid is not examined further for its audit or content. A detected
/// request error (a malformed uid or precondition, invalid audit input, a duplicate target in a contribution, a missing
/// version, a contribution version create or update without content (an EHR create without an EHR_STATUS gets the
/// default status instead), a supplied EHR_STATUS without its mandatory <c>subject</c> (its content is then not checked,
/// so none of that status's content errors accompany it), content of the wrong kind for the operation as the request itself shows
/// it) is <see cref="Invalid"/> (400), which lists the detected request errors first and then any detected content
/// errors. (b) Otherwise a detected content error (a COMPOSITION or EHR_STATUS that breaks an RM rule, has no canonical
/// JSON form or is not of a registered RM type, or an EHR_STATUS whose subject has an incomplete external_ref) is
/// <see cref="Unprocessable"/> (422), listing the content errors alone. (b2) Then, for a plan without errors, the
/// template check: each COMPOSITION that a create or update writes, directly or as a contribution version (not an
/// EHR_STATUS, not a delete), is validated against the operational template its <c>archetype_details.template_id</c>
/// names, as provisioned in the tenant, and as it will be stored: with the version uid the commit assigns (version 1 of a
/// new object, or the version after the preceding one), whatever uid the content carried. So the composition routes and
/// contributions read the template store after
/// planning, and before anything else in the store. No template id, a template the tenant has not provisioned, or any
/// finding of the template validator (an <c>unsupported-constraint</c> included, and the parser's warnings about the
/// template itself) is <see cref="Unprocessable"/> (422), listing the findings version by version in request order (a
/// contribution prefixes each with its <c>versions[i]</c>) until the check stops at a terminal finding, after which no
/// later version's template is read or validated. The validator's work is bounded per COMPOSITION
/// (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerComposition"/>) and per command, a direct
/// <c>POST</c> or <c>PUT</c> or a whole contribution sharing one budget
/// (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerCommand"/>): the validator reports a fixed
/// <c>unsupported-constraint</c> work-limit finding when a work charge is denied, replacing any other finding for that
/// COMPOSITION, so the command is 422 and nothing is committed; that finding is terminal. Once the command's budget is
/// spent, a later COMPOSITION may instead fail before any work charge (it has no template, names an unknown template,
/// or its template's findings reach the diagnostic limit first) and return those findings, and the check goes on.
/// Findings beyond the validator's diagnostic text limit for one COMPOSITION are not listed; a <c>diagnostic-limit</c>
/// finding at <c>/</c> says so. The findings of the whole command are bounded too, in number
/// (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxFindingsPerCommand"/>) and in characters, version labels
/// included (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxFindingCharactersPerCommand"/>): the finding that
/// would exceed either is replaced by one fixed, unlabelled finding at <c>/</c>, which is terminal. So are the distinct
/// template ids the command looks up, each once whether or not the tenant has it
/// (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxTemplatesPerCommand"/>): a COMPOSITION naming one more
/// is not checked, its template is not read, and one fixed, unlabelled finding at <c>/</c> ends the check. One
/// exception: an
/// update, a direct <c>PUT</c> or a contribution update
/// version, whose preceding version is numbered <c>int.MaxValue</c> is not template-checked, since no version can follow it
/// and the update can never commit (its version uid does not exist). It is answered from the store alone, as in (c): even
/// a COMPOSITION that names no template, or breaks its template, gets <see cref="NotFound"/> when the target is missing,
/// <see cref="VersionConflict"/> when the preceding version is stale (it is an update; <see cref="NotLatest"/> is for
/// deletes only), or <see cref="Invalid"/>
/// when it is the latest, and never 422 for the template. (c) Only a plan without errors whose COMPOSITIONs conform to
/// their templates (the exception aside) reaches the other checks that need the store, each returned alone: for a contribution, a contribution uid
/// already used (<see cref="AlreadyExists"/>); then the EHR not found, then the EHR not modifiable when a composition is
/// written; then, version by version in request order, the preceding version's object missing, the stored kind of that
/// object differing from the content's (<see cref="Invalid"/>, or <see cref="NotFound"/> on a route that names the
/// kind), for an EHR_STATUS update whose EHR the pre-planning lookup did not find (it was created since) the content
/// uid not naming the status now stored (<see cref="Invalid"/>), the preceding version not being the latest, the
/// latest being a deletion that is deleted again (<see cref="Invalid"/>), and the latest being the last version number
/// (<c>int.MaxValue</c>), which no version can follow (<see cref="Invalid"/>), and, for an update that carries a
/// COMPOSITION, that COMPOSITION keeping the archetype and the persistence of the version it follows (the latest, or for
/// a restore the composition its deletion deleted: the VERSIONED_COMPOSITION invariants, see the README), else
/// <see cref="Unprocessable"/> with a fixed text per broken rule; and finally the store's own atomic repeat of
/// these checks and its uniqueness checks (a uid or subject already used). For a contribution that carries its own
/// uid, any failure after the first uid check is checked again: if a concurrent commit has used that uid since, the
/// answer is <see cref="AlreadyExists"/> instead, so a replay is never told its versions conflict. So a request error
/// that only the store can detect (a stored predecessor of another kind,
/// a delete of a tombstone) is never reported next to a content error: when planning detected no request error, that
/// request is 422 with the content errors alone. When planning did detect one (an invalid contribution audit, say), the
/// answer is 400 and the checks after planning are skipped. Likewise a template finding is never displaced by a check in
/// (c): a COMPOSITION that does not conform to its template is 422 even when, say, the EHR does not exist or the
/// contribution uid is already used, except for an update whose preceding version is numbered <c>int.MaxValue</c>
/// (see (b2)), which is not template-checked.
/// </para>
/// <para>
/// On the versioned-object routes, <c>/version</c> selects by time or defaults to the latest;
/// <c>/version/{version_uid}</c> selects by uid alone. Parsing <c>version_at_time</c> is the Api layer's responsibility:
/// the handlers receive a nullable <see cref="DateTimeOffset"/>, so malformed time text cannot produce a handler error.
/// </para>
/// <list type="table">
/// <listheader><term>Endpoint</term><description>Case: status (headers)</description></listheader>
/// <item>
/// <term><c>POST /ehr</c></term>
/// <description>
/// <see cref="Invalid"/> (invalid audit input, or a supplied EHR_STATUS without a <c>subject</c>; an absent one is
/// defaulted): 400. <see cref="Unprocessable"/> (the EHR_STATUS breaks an RM rule): 422, which the Api answers 400 on
/// this route (its <c>UnprocessableAsBadRequest</c> context: the ITS-REST response set lists 400 but no 422), with the
/// same message and errors. <see cref="AlreadyExists"/> (the subject already has an EHR): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>PUT /ehr/{ehr_id}</c></term>
/// <description>
/// <see cref="Invalid"/> (the nil UUID as EHR id, invalid audit input, or a supplied EHR_STATUS without a <c>subject</c>): 400; a nil EHR id is answered on its own,
/// before the EHR_STATUS and audit are planned, so their errors are not listed with it. <see cref="Unprocessable"/> (the
/// EHR_STATUS breaks an RM rule): 422, which the Api answers 400 on this route (<c>UnprocessableAsBadRequest</c>, as
/// for <c>POST /ehr</c>). <see cref="AlreadyExists"/> (the EHR id is taken, or the subject already has an EHR): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}</c></term>
/// <description><see cref="EhrNotFound"/>: 404.</description>
/// </item>
/// <item>
/// <term><c>GET /ehr?subject_id=...&amp;subject_namespace=...</c></term>
/// <description><see cref="NotFound"/> (no EHR for the subject): 404.</description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/ehr_status[?version_at_time=...]</c>, <c>GET /ehr/{ehr_id}/ehr_status/{version_uid}</c></term>
/// <description>
/// <see cref="Invalid"/> (a malformed version uid, or one together with <c>version_at_time</c>): 400.
/// <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (no version with the uid, or none at the time): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>PUT /ehr/{ehr_id}/ehr_status</c> (<c>If-Match</c>)</term>
/// <description>
/// <see cref="Invalid"/> (a malformed <c>If-Match</c> version uid, invalid audit input, an EHR_STATUS without a
/// <c>subject</c>, or a content uid that does not
/// name the EHR's EHR_STATUS: an OBJECT_VERSION_ID of another object, or a HIER_OBJECT_ID that is not its bare UUID,
/// extensions included, or the preceding version is the last version number (<c>int.MaxValue</c>), which no version can
/// follow): 400. <see cref="Unprocessable"/> (the EHR_STATUS breaks an RM rule): 422, which the Api answers 400 on
/// this route (<c>UnprocessableAsBadRequest</c>, as for <c>POST /ehr</c>).
/// <see cref="EhrNotFound"/>: 404. <see cref="VersionConflict"/> (stale
/// <c>If-Match</c>): 412, <c>ETag</c> = latest version uid. <see cref="AlreadyExists"/> (another EHR has the subject):
/// 409. Allowed when the EHR is not modifiable, so never <see cref="NotModifiable"/>.
/// </description>
/// </item>
/// <item>
/// <term><c>POST /ehr/{ehr_id}/composition</c></term>
/// <description>
/// <see cref="Invalid"/> (invalid audit input): 400. <see cref="Unprocessable"/> (the COMPOSITION breaks an RM rule,
/// or does not conform to its template: it names none, the tenant has not provisioned it, or the template validator
/// reports a finding): 422. <see cref="EhrNotFound"/>: 404.
/// <see cref="NotModifiable"/>: 409. <see cref="AlreadyExists"/> (the template changed again while the composition was
/// being committed): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>PUT /ehr/{ehr_id}/composition/{versioned_object_uid}</c> (<c>If-Match</c>)</term>
/// <description>
/// <see cref="Invalid"/> (a malformed <c>If-Match</c> version uid, invalid audit input, or a content uid that does not
/// name the versioned object: an OBJECT_VERSION_ID of another object, or a HIER_OBJECT_ID that is not its bare UUID,
/// extensions included, or the preceding version is the last version number (<c>int.MaxValue</c>), which no version can
/// follow): 400. <see cref="Unprocessable"/> (the COMPOSITION breaks an RM rule, or does not conform to
/// its template as for <c>POST</c>): 422. The template is not checked when the <c>If-Match</c> version is numbered
/// <c>int.MaxValue</c>: such a request gets the store-dependent answer even if the COMPOSITION would fail its template
/// (<see cref="NotFound"/> when the composition is missing, <see cref="VersionConflict"/> when stale, <see cref="Invalid"/>
/// when it is the latest), never 422 for the template.
/// <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no
/// composition with the uid): 404. <see cref="NotModifiable"/>: 409. <see cref="VersionConflict"/> (stale
/// <c>If-Match</c>): 412, <c>ETag</c> = latest version uid. <see cref="Unprocessable"/> (checked after those, against the
/// version the update follows: the COMPOSITION has another <c>archetype_node_id</c>, ordinally, or a category of the other
/// persistence, also for a restore of a deleted composition, compared with the composition the deletion deleted): 422.
/// <see cref="AlreadyExists"/> (the template changed again while the
/// update was being committed): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>DELETE /ehr/{ehr_id}/composition/{preceding_version_uid}</c></term>
/// <description>
/// <see cref="Invalid"/> (a malformed version uid, invalid audit input, the latest version is already a deletion, or the
/// preceding version is the last version number (<c>int.MaxValue</c>), which no version can follow):
/// 400. <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no composition with the uid's object): 404.
/// <see cref="NotModifiable"/>: 409. <see cref="NotLatest"/> (the uid is not the latest version, even when the latest is
/// a deletion): 409, <c>ETag</c> = latest version uid.
/// </description>
/// </item>
/// <item>
/// <term><c>POST /ehr/{ehr_id}/contribution</c> (no <c>If-Match</c>)</term>
/// <description>
/// <see cref="Invalid"/> (planning-time request errors: an empty contribution, an invalid audit, version or contribution
/// uid, a create or update with no content (a delete keeps no content; a FOLDER there names the directory as what it
/// deletes), an EHR_STATUS version without a
/// <c>subject</c>, a duplicate target, a second FOLDER version (<c>versions: a contribution can change the EHR's directory
/// only once.</c>, listed once), content of the wrong
/// kind for the operation as the request shows it): 400, listing the detected request errors of the audit and the
/// versions first and then any detected content errors. <see cref="Unprocessable"/> (no detected request error, only
/// content errors: a version's COMPOSITION, EHR_STATUS or FOLDER breaks an RM rule, has no canonical JSON form, is not of a
/// registered RM type, or an EHR_STATUS has an incomplete subject external_ref, or a FOLDER breaks a directory bound or
/// rule as on the DIRECTORY writes; or, checked only when there is none of
/// those, a version's COMPOSITION does not conform to its template, the versions being checked in request order until
/// a terminal finding (a work-limit finding, the command's finding or template limits; see (b2) above) and each except
/// an update whose preceding version is numbered <c>int.MaxValue</c>, which can never commit and is answered from the
/// store instead; each error prefixed with its <c>versions[i]</c>, but a fixed finding at <c>/</c> about the command's
/// limits): 422, which the Api answers 400 on this route (<c>UnprocessableAsBadRequest</c>, as for <c>POST /ehr</c>).
/// <see cref="NotSupported"/> (a FOLDER version, and the storage does not implement <c>IFolderStore</c>): 501, after
/// planning and before the template check (nothing is read), with the DIRECTORY routes' text. Only a plan without errors whose COMPOSITIONs
/// conform reaches the store-dependent
/// cases, each returned alone:
/// <see cref="AlreadyExists"/> (the contribution uid is already used): 409. <see cref="EhrNotFound"/>: 404.
/// <see cref="NotModifiable"/>: 409. Then per version in request order: <see cref="NotFound"/> (a preceding version's
/// object is not in the EHR): 404; <see cref="Invalid"/> (the stored object is of another kind than the version's
/// content; a delete without content deletes a stored COMPOSITION or the directory, so a delete of an EHR_STATUS is this
/// mismatch, read as the implied COMPOSITION): 400; <see cref="NotSupported"/> (a delete without content whose stored
/// object is the directory, and the storage (its versioned object store or unit of work) does not implement
/// <c>IFolderStore</c>): 501; <see cref="VersionConflict"/>
/// or <see cref="NotLatest"/> (a version's <c>preceding_version_uid</c> is not the latest, checked before any
/// tombstone): 409, not 412, since the request carries no precondition header; <see cref="Invalid"/> (a delete naming the
/// latest version, which is already a deletion): 400. These Invalid answers never list content errors. Also
/// <see cref="Invalid"/> (a version's preceding version is the latest and is the last version number
/// (<c>int.MaxValue</c>), which no version can follow): 400; <see cref="Unprocessable"/> (a version's COMPOSITION update,
/// once its preceding version is found to be the latest, has another archetype or a category of the other persistence
/// than the version it follows; each fixed text prefixed with the version's <c>versions[i]</c>): 400, as the content
/// errors above; and <see cref="Invalid"/> (a delete without content found to
/// change the directory next to another FOLDER version: the one-directory text above): 400. Last, the store's atomic checks:
/// <see cref="AlreadyExists"/> (the contribution uid, or a created versioned object's uid, is already used, or another EHR
/// has the subject, or the EHR already has a directory (a FOLDER create; also a deleted directory): "The EHR already has a
/// directory.", or a version's template changed again while the contribution was being committed): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/composition/{uid_based_id}[?version_at_time=...]</c></term>
/// <description>
/// <see cref="Invalid"/> (a malformed <c>uid_based_id</c>, or a version uid together with <c>version_at_time</c>): 400.
/// <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (including a <c>uuid::extension</c> HIER_OBJECT_ID, which
/// this server never mints): 404. A deleted version is not a problem: it is answered 204
/// with no body (see <see cref="Versioning.VersionView.IsDeleted"/>).
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/contribution/{contribution_uid}</c></term>
/// <description><see cref="EhrNotFound"/>: 404. <see cref="NotFound"/>: 404.</description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}</c></term>
/// <description>
/// 200 with the VERSIONED_COMPOSITION, also when its latest version is a deletion. <see cref="EhrNotFound"/>: 404.
/// <see cref="NotFound"/> (the EHR has no composition with the uid): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/revision_history</c></term>
/// <description>
/// 200 with the REVISION_HISTORY: every version, a deletion included, with its commit audit. <see cref="EhrNotFound"/>:
/// 404. <see cref="NotFound"/> (the EHR has no composition with the uid): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/version[?version_at_time=...]</c></term>
/// <description>
/// 200 with the latest VERSION or the VERSION current at the requested time, including a deleted VERSION (lifecycle
/// state 523 and its commit audit). <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no composition
/// with the object uid, or the composition had no version at the requested time): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/version/{version_uid}</c></term>
/// <description>
/// 200 with the specified VERSION, including a deleted VERSION. <see cref="Invalid"/> (malformed version uid): 400.
/// <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no composition with the object uid, or that
/// composition has no such version, including a version uid belonging to another object or EHR): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/versioned_ehr_status</c></term>
/// <description>
/// 200 with the VERSIONED_EHR_STATUS. <see cref="EhrNotFound"/>: 404. Every EHR has its EHR_STATUS, so never
/// <see cref="NotFound"/>.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/versioned_ehr_status/revision_history</c></term>
/// <description>
/// 200 with the REVISION_HISTORY: every version with its commit audit. <see cref="EhrNotFound"/>: 404. Never
/// <see cref="NotFound"/>, as above.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/versioned_ehr_status/version[?version_at_time=...]</c></term>
/// <description>
/// 200 with the latest VERSION or the VERSION current at the requested time. Every EHR has an EHR_STATUS and it cannot
/// be deleted. <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (only when the status had no version at the
/// requested time): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/versioned_ehr_status/version/{version_uid}</c></term>
/// <description>
/// 200 with the specified EHR_STATUS VERSION. <see cref="Invalid"/> (malformed version uid): 400.
/// <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR's status has no such version, including a version
/// uid belonging to another object or EHR): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>POST /ehr/{ehr_id}/directory</c> (<c>CreateDirectoryCommand</c>)</term>
/// <description>
/// 201. <see cref="NotSupported"/> (the storage has no directory capability): 501, before anything is read.
/// <see cref="Invalid"/> (invalid audit input): 400. <see cref="Unprocessable"/> (the FOLDER breaks a bound, an RM rule or
/// a directory rule): 422, which the Api answers 400 on the DIRECTORY routes (<c>UnprocessableAsBadRequest</c>: their
/// ITS-REST response sets list no 422). <see cref="EhrNotFound"/>: 404. <see cref="NotModifiable"/>: 409.
/// <see cref="AlreadyExists"/> (the EHR already has a directory, also a deleted one): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>PUT /ehr/{ehr_id}/directory</c> (<c>If-Match</c>, <c>UpdateDirectoryCommand</c>)</term>
/// <description>
/// 200 (or 204, as the Api renders <c>Prefer</c>); a deleted directory is restored. <see cref="NotSupported"/>: 501, before
/// anything is read. <see cref="Invalid"/> (a malformed <c>If-Match</c>, invalid audit input, a FOLDER uid naming another
/// object, or the <c>If-Match</c> version is the latest and numbered <c>int.MaxValue</c>): 400. <see cref="Unprocessable"/>
/// (as for <c>POST</c>): 400 on this route. <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no
/// directory): 404. <see cref="NotModifiable"/>: 409. <see cref="VersionConflict"/> (stale <c>If-Match</c>, or a version of
/// another object): 412, <c>ETag</c> = latest version uid.
/// </description>
/// </item>
/// <item>
/// <term><c>DELETE /ehr/{ehr_id}/directory</c> (<c>If-Match</c>, <c>DeleteDirectoryCommand</c>)</term>
/// <description>
/// 204. <see cref="NotSupported"/>: 501, before anything is read. <see cref="Invalid"/> (a malformed <c>If-Match</c>,
/// invalid audit input, the latest version is already a deletion, or it is numbered <c>int.MaxValue</c>): 400.
/// <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no directory): 404. <see cref="NotModifiable"/>: 409.
/// <see cref="VersionConflict"/> (stale <c>If-Match</c>, or a version of another object): 412, <c>ETag</c> = latest version
/// uid; never <see cref="NotLatest"/>, unlike the composition delete.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/directory[?version_at_time=...&amp;path=...]</c>, <c>GET /ehr/{ehr_id}/directory/{version_uid}[?path=...]</c>
/// (<c>GetDirectoryQuery</c>)</term>
/// <description>
/// 200 with the FOLDER at the path. A latest or at-time version that is a deletion is not a problem: it is answered 204
/// with no body (<c>DirectoryView.IsDeleted</c>), whatever the path. <see cref="NotSupported"/>: 501, before anything is
/// read. <see cref="Invalid"/> (a malformed version uid, or one together with a time): 400. <see cref="EhrNotFound"/>: 404.
/// <see cref="NotFound"/> (the EHR has no directory, no version with the uid, the uid names a deletion, no version at the
/// time, or no folder at the path): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}/tags</c> (<c>ListEhrItemTagsQuery</c>)</term>
/// <description>
/// 200 with the tags of every target of the EHR, filtered. <see cref="NotSupported"/> (the storage has no item tag port):
/// 501, before anything is read. <see cref="EhrNotFound"/>: 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET</c>, <c>PUT</c> <c>/ehr/{ehr_id}/composition/{uid_based_id}/tags</c> and
/// <c>/ehr/{ehr_id}/ehr_status/{uid_based_id}/tags</c>, <c>DELETE .../tags/{key}</c> (<c>GetItemTagsQuery</c>,
/// <c>SetItemTagsCommand</c>, <c>DeleteItemTagCommand</c>)</term>
/// <description>
/// 200 with the target's tags (<c>GET</c>, <c>PUT</c>); the Api answers <c>DELETE</c> 204 (ITS-REST 1.1.0), the request
/// returning the number removed for the Api's use. <see cref="NotSupported"/> (no item tag port): 501,
/// before anything is read. <see cref="Invalid"/>: 400, for a <c>uid_based_id</c> that is neither a version uid nor a
/// versioned object uid and, for <c>PUT</c>, the errors of the body, each fixed and prefixed <c>tags[i]: </c>.
/// <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no such target, or, for <c>DELETE</c>, the target has
/// no tag with the key): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>POST /definition/template/adl1.4</c></term>
/// <description>
/// The handler answers success with the template's metadata (<c>TemplateView</c>), which is what the Api renders from,
/// not the response body: the Api answers 201 and, as the <c>Prefer</c> header asks, an empty body
/// (<c>return=minimal</c>, the default), the template id (<c>return=identifier</c>, a JSON object with its
/// <c>template_id</c>) or the OPT XML (<c>return=representation</c>; the stored text, which is the uploaded text).
/// <see cref="Invalid"/> (not a syntactically valid OPT 1.4 document, named by line and position alone, since the
/// parser's reason quotes the document; text with an unpaired surrogate; a template id that fails the path-segment
/// policy of the get route below (contains <c>/</c> or <c>\</c>, is <c>.</c> or
/// <c>..</c>, or contains a control character; refused with a fixed message that does not quote it; or one longer than
/// <see cref="OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes"/> UTF-8 bytes, also a fixed message, so no template is
/// stored that the get route's segment bound refuses); or a blank concept): 400. A
/// template the parser reads with warnings is accepted, and every composition commit against it is then 422.
/// A template id the tenant already has (<see cref="Templates.TemplateUploadOptions.Reupload"/>): with the opt-in
/// <c>ReplaceUnreferenced</c> policy, the stored text again is success (201, the stored template's metadata, nothing
/// changed); different text replaces the template (201, the new metadata) when the storage can replace templates, no
/// stored composition uses it and the tenant's FHIR Connect bootstrap does not depend on it, else
/// <see cref="AlreadyExists"/> (409): "A template with this template id already exists in the tenant and is used by stored
/// compositions, so it cannot be replaced." when one does or the bootstrap depends on it, "A template with this template
/// id already exists in the tenant." when the storage cannot (never 501). When the storage can replace templates, the store
/// decides "the stored text", "replaced" and "in use" in one atomic step, so concurrent uploads of one new text all
/// succeed with the first's metadata, even after a composition was committed against it; the one residual
/// "A template with this template id already exists in the tenant." (409) there is a template deleted after the upload
/// found its id taken and then taken again by another add, whatever its text (the upload's own text included), before the
/// upload's one retry, itself an add. With the default <c>Reject</c> policy every
/// upload of a taken id is that last <see cref="AlreadyExists"/> (409).
/// </description>
/// </item>
/// <item>
/// <term><c>GET /definition/template/adl1.4</c> (<c>ListTemplatesQuery</c>: <c>template_id</c>, <c>concept</c>,
/// <c>offset</c>, <c>fetch</c>)</term>
/// <description>
/// 200 with the tenant's templates ordered by template id (ordinal), those the patterns select, paged.
/// <see cref="Invalid"/> (a negative <c>offset</c> or <c>fetch</c>: "offset and fetch must not be negative."): 400, before
/// anything is read.
/// </description>
/// </item>
/// <item>
/// <term>Template replacement (an admin route of the Api, a later task; <c>ReplaceTemplateCommand</c>)</term>
/// <description>
/// Success (the status is the Api route's) with the new template's metadata; an OPT whose text is the stored text
/// (ordinal) writes nothing and succeeds with the stored template's metadata, whether or not a stored composition uses
/// it. <see cref="NotSupported"/> (the template store does not implement
/// <c>ITemplateLifecycle</c> or the unit of work is not <c>IEnforcesTemplateRevisions</c>): 501, before anything is read.
/// <see cref="Invalid"/> (the upload's OPT refusals, with its texts; or the OPT's template id is not the request's,
/// ordinally): 400. <see cref="NotFound"/> (the tenant has no template with the id): 404. <see cref="AlreadyExists"/> (a
/// stored composition uses the template, or the tenant's FHIR Connect bootstrap depends on it: "The template is used by
/// stored compositions, so it cannot be replaced."): 409.
/// </description>
/// </item>
/// <item>
/// <term>Template deletion (an admin route of the Api, a later task; <c>DeleteTemplateCommand</c>)</term>
/// <description>
/// Success (the status is the Api route's) with the deleted template's metadata. <see cref="NotSupported"/> (as for the replacement): 501, before anything is
/// read. <see cref="NotFound"/>: 404. <see cref="AlreadyExists"/> (a stored composition uses the template, or the tenant's
/// FHIR Connect bootstrap depends on it: "The template is used by stored compositions, so it cannot be deleted."): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /definition/template/adl1.4/{template_id}</c></term>
/// <description>
/// 200 with the OPT XML as uploaded. The stored text keeps its own XML declaration (and any BOM), which can name an
/// encoding other than the one the Api writes; the Api must therefore serve the bytes encoded in the declared encoding
/// (or rewrite the declaration consistently), with a matching <c>charset</c>, so the declaration never contradicts the
/// bytes. The same holds for <c>return=representation</c> on the upload. <see cref="NotFound"/> (the tenant has no
/// template with the id, compared
/// ordinally): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /query/aql?q=...</c>, <c>POST /query/aql</c> (<c>q</c>, <c>query_parameters</c>, <c>offset</c>,
/// <c>fetch</c>, <c>ehr_id</c>)</term>
/// <description>
/// 200 with the RESULT_SET (<c>AqlResultSet</c>). <see cref="Invalid"/>: 400, with one fixed sentence that never quotes
/// the query, its parameters or the store's reason, for a negative <c>offset</c> or <c>fetch</c>; a query that is not
/// valid AQL (named by the line and column of its first issue alone); an <c>ehr_id</c> given for a query whose FROM does
/// not start with an EHR, or names an EHR id of its own; a result above the store's row or size limit.
/// <see cref="AqlUnsupported"/>: 400 for a construct or value the store cannot execute.
/// <see cref="EhrNotFound"/> (an <c>ehr_id</c> given that is not an EHR of the tenant): 404. <see cref="NotSupported"/>
/// (the store does not execute AQL at all, as the in-memory store): 501. <see cref="ServiceUnavailable"/> (the store
/// refused to admit the query now): 503. <see cref="QueryTimeout"/> (the store stopped the query at its time limit): 408.
/// The AQL guardrails
/// (<see cref="Queries.AqlGuardrailOptions.MaxFetch"/>, <see cref="Queries.AqlGuardrailOptions.MaxLimit"/>) add
/// <see cref="Invalid"/> 400 for a <c>fetch</c> or a <c>LIMIT</c> above the configured maximum, with a fixed sentence that
/// states the maximum.
/// </description>
/// </item>
/// <item>
/// <term><c>PUT /definition/query/{name}[/{version}]</c> (<c>query_type</c>; <c>StoreQueryCommand</c>)</term>
/// <description>
/// 200 with the stored query (<c>StoredQueryView</c>). <see cref="NotSupported"/> (the storage has no stored query port):
/// 501, before the input is read. <see cref="Invalid"/>: 400, with one fixed sentence that quotes no submitted value, for
/// a name that is not a qualified query name, a version that is not <c>M</c>, <c>M.m</c> or <c>M.m.p</c>, a
/// <c>query_type</c> other than <c>AQL</c>, a query that is empty or not valid AQL (named as for the ad-hoc query), or a
/// next version that would pass <c>int.MaxValue</c> in the patch. <see cref="AlreadyExists"/> (the exact name and version
/// exist, or a concurrent writer kept taking the chosen version): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /definition/query/{name pattern}</c> (<c>ListStoredQueriesQuery</c>)</term>
/// <description>
/// 200 with every version of every matching query. <see cref="NotSupported"/> (no stored query port): 501, before the
/// pattern is read. <see cref="Invalid"/> (a pattern with characters other than ASCII letters, digits and
/// <c>_ . : -</c>, or over 255 characters): 400.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /definition/query/{name}/{version}</c> (<c>GetStoredQueryQuery</c>)</term>
/// <description>
/// 200 with the stored query. <see cref="NotSupported"/> (no stored query port): 501, before the input is read.
/// <see cref="Invalid"/> (a name or a version that is not valid): 400. <see cref="NotFound"/> (the tenant has no stored
/// query with the name and a matching version): 404.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /query/{name}[/{version}]</c>, <c>POST /query/{name}[/{version}]</c> (<c>ExecuteStoredQuery</c>)</term>
/// <description>
/// 200 with the RESULT_SET, which carries the query's name. <see cref="NotSupported"/> (the storage has no stored query
/// port: 501, before the input is read; or, as for the ad-hoc query, it does not execute AQL at all: 501).
/// <see cref="Invalid"/> (a name or a version that is not valid: 400; then every <see cref="Invalid"/> of the ad-hoc query
/// above, since the stored text is run by the ad-hoc handler). <see cref="NotFound"/> (the tenant has no stored query with
/// the name and a matching version): 404. <see cref="EhrNotFound"/>, <see cref="ServiceUnavailable"/>, <see cref="QueryTimeout"/> and
/// <see cref="AqlUnsupported"/> as for the ad-hoc query.
/// </description>
/// </item>
/// <item>
/// <term><c>POST $toopenehr?templateId=...</c> (FHIR Connect)</term>
/// <description>
/// 200 with the Parameters (<c>ToOpenEhrView</c>), also when the engine reports issues or produced no COMPOSITION.
/// <see cref="NotSupported"/> (the tenant has no FHIR Connect engine): 501. <see cref="Invalid"/> (no
/// <c>templateId</c>, or one the tenant's engine does not map to): 400.
/// </description>
/// </item>
/// <item>
/// <term><c>POST $commit?templateId=...</c> (FHIR Connect)</term>
/// <description>
/// 201 with the Parameters (<c>CommitFhirView</c>) when a new composition was created, 200 when the associated one was
/// updated or a committed receipt was replayed. <see cref="NotSupported"/>: 501, and <see cref="Invalid"/> (the
/// <c>templateId</c>): 400, as for <c>$toopenehr</c>; also <see cref="NotSupported"/> (501, before anything else) when the
/// storage does not enforce the commit preconditions (its unit of work is not <c>IEnforcesSubjectLinkIdentity</c>, which
/// compares the whole FHIR Patient link, not only its key).
/// <see cref="Unprocessable"/> (the source is not confirmed as
/// admitted, the conversion has a fatal or error issue, there is no Patient subject or it is on another FHIR server,
/// the EHR linked to its subject key has a subject that is not a FHIR Patient link,
/// the source version's receipt is committed but not for this request's Patient or not in the EHR now linked to them,
/// so it is not replayed: "The FHIR resource version was committed for another Patient.",
/// the resource is associated with another EHR, or the COMPOSITION breaks an RM rule or its template, or, updating the
/// associated composition, has another archetype or a category of the other persistence than the version it follows):
/// 422, never
/// answered 400. <see cref="NotModifiable"/> (the Patient's EHR): 409. <see cref="Invalid"/> (the associated
/// composition's latest version is the last version number, <c>int.MaxValue</c>): 400. <see cref="AlreadyExists"/>
/// (concurrent commits invalidated every attempt, a template replaced or deleted after an attempt's template check
/// included; a stale version is planned again, never answered
/// <see cref="VersionConflict"/>; or a committed receipt's contribution does not hold exactly one composition version
/// with content, so there is nothing to replay whoever the Patient is: "The committed FHIR resource version cannot be
/// replayed."): 409. The two receipt answers differ in cause and come in a fixed order: the receipt's contribution is
/// looked up in the requesting Patient's EHR first, and one not found there is the wrong-Patient refusal (422, as the
/// other subject refusals). Only a contribution found there whose shape cannot be replayed is the 409, a conflict with
/// what another writer stored, for which there is no server-error problem type; a replayable one whose composition's
/// FEEDER_AUDIT subject names another Patient is again the 422. <see cref="AlreadyExists"/> also when a physical delete
/// erased the FHIR source version, the source, or (for a new EHR) its Patient, so the store refuses it: 409 with
/// <c>ContributionCommitter.SourcePurgedMessage</c>, "The FHIR source was physically deleted from this server and is not
/// ingested again.", nothing written and never planned again. <see cref="NotFound"/> when a source without a version id
/// was committed and its new composition physically deleted before it could be read back: 404 with "The committed
/// composition was physically deleted before it could be read back." (committing it again would re-create the erased
/// data). A server fault, with no problem type: when the tenant keeps tombstone digests under a retained key id the purge
/// key provider no longer has, the store throws <c>PurgeKeyUnavailableException</c>, nothing written (fail closed, even
/// when the source matches under another key id), which the Api answers 500.
/// </description>
/// </item>
/// <item>
/// <term><c>POST $tofhir</c> (FHIR Connect)</term>
/// <description>
/// 200 with the Bundle (<c>ToFhirView</c>), also when the engine reports issues or produced no Bundle.
/// <see cref="Invalid"/> (a <c>patient</c> parameter): 400, before anything else. <see cref="NotSupported"/> (the tenant
/// has no FHIR Connect engine): 501. <see cref="Invalid"/> (not exactly one source, an inline composition over its size
/// limit or not canonical JSON for a COMPOSITION, a malformed <c>uid</c>, a COMPOSITION that names no template or one
/// the tenant's engine does not map to): 400. <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no
/// composition with the uid, including a <c>uuid::extension</c> uid, or the composition is deleted): 404.
/// </description>
/// </item>
/// <item>
/// <term>FHIR Connect reload (the Api's admin route; <c>BootstrapFhirConnectCommand</c>)</term>
/// <description>
/// 200 with the counts (<c>FhirConnectBootstrapView</c>), also when the tenant has no bootstrap folder.
/// <see cref="NotSupported"/> (the FHIR integration does not serve the tenant): 501. <see cref="Invalid"/> (a bootstrap
/// file or mapping is refused; the engine in place is kept): 400.
/// </description>
/// </item>
/// <item>
/// <term><c>DELETE /admin/ehr/{ehr_id}</c> (<c>PurgeEhrCommand</c>) and <c>DELETE /admin/ehr/{ehr_id}/composition/{versioned_object_uid}</c>
/// (<c>PurgeCompositionCommand</c>), admin routes</term>
/// <description>
/// 204, also when an earlier physical delete already removed the target (<c>PurgeView.AlreadyPurged</c>).
/// <see cref="NotSupported"/> (the unit of work is not an <c>IPhysicalDelete</c>, or the tenant has no purge key): 501,
/// before the request is looked at or anything is read. <see cref="Invalid"/> (a <c>versioned_object_uid</c> that is not a
/// hyphenated UUID, an actor that is not well formed, an undefined reason; each a fixed sentence): 400.
/// <see cref="EhrNotFound"/>: 404. <see cref="NotFound"/> (the EHR has no composition with the uid): 404.
/// <see cref="AlreadyExists"/> (a FHIR ingestion receipt for the target is pending, or the purge exceeds the server's
/// synchronous bound; nothing changed): 409.
/// </description>
/// </item>
/// </list>
/// </remarks>
public abstract record OpenEhrProblem
{
    private OpenEhrProblem()
    {
    }

    /// <summary>The EHR does not exist in the tenant. HTTP 404 on every endpoint.</summary>
    public sealed record EhrNotFound(Guid EhrId) : OpenEhrProblem;

    /// <summary>
    /// A composition, version, contribution, versioned object, subject's EHR, template, EHR directory or folder at a
    /// directory path does not exist. HTTP 404 on every endpoint.
    /// </summary>
    public sealed record NotFound(string Message) : OpenEhrProblem;

    /// <summary>
    /// The EHR id is taken, the subject already has an EHR, the contribution uid is already used in the tenant, the
    /// versioned object exists, the EHR already has a directory, the tenant already has a template with the template id (or one stored compositions use,
    /// which cannot be replaced or deleted), a composition's template changed again while it was being committed, or a
    /// FHIR <c>$commit</c> was invalidated by concurrent commits on every attempt it is allowed or found a committed receipt
    /// it cannot replay, or ingests a FHIR source a physical delete erased (the source, one of its versions, or a new
    /// EHR's Patient), or a physical delete is refused while a FHIR ingestion receipt for its target is pending or because
    /// it exceeds the server's synchronous bound. HTTP 409 on every endpoint.
    /// </summary>
    public sealed record AlreadyExists(string Message) : OpenEhrProblem;

    /// <summary>
    /// An update's preceding version is not the latest. <paramref name="LatestVersionUid"/> is the latest version. On a
    /// direct update with <c>If-Match</c> (<c>PUT .../composition/{versioned_object_uid}</c>,
    /// <c>PUT .../ehr_status</c>, <c>PUT .../directory</c>) and on the directory delete (<c>DELETE .../directory</c>): HTTP
    /// 412 with the <c>ETag</c> set to <paramref name="LatestVersionUid"/>. On a contribution POST, which has no
    /// <c>If-Match</c>: HTTP 409.
    /// </summary>
    public sealed record VersionConflict(ObjectVersionId LatestVersionUid, string Message) : OpenEhrProblem;

    /// <summary>
    /// A delete's preceding version is not the latest (also when the latest is itself a deletion).
    /// <paramref name="LatestVersionUid"/> is the latest version. On <c>DELETE .../composition/{preceding_version_uid}</c>:
    /// HTTP 409 with the <c>ETag</c> set to <paramref name="LatestVersionUid"/>. On a contribution POST: HTTP 409.
    /// </summary>
    public sealed record NotLatest(ObjectVersionId LatestVersionUid, string Message) : OpenEhrProblem;

    /// <summary>
    /// The EHR's EHR_STATUS has <c>is_modifiable</c> false, so its compositions and its directory cannot change (its
    /// EHR_STATUS still can). HTTP 409 on every endpoint that writes a composition or the directory.
    /// </summary>
    public sealed record NotModifiable(Guid EhrId) : OpenEhrProblem;

    /// <summary>
    /// The request is malformed or contradicts itself (for example a change type that contradicts the operation,
    /// content of the wrong kind, or a delete of a composition whose latest version is already a deletion). HTTP 400 on
    /// every endpoint; <paramref name="Errors"/> become the body's <c>errors</c>.
    /// </summary>
    /// <remarks>
    /// Invalid is for the request around the content: malformed or contradictory parameters and preconditions (uids,
    /// <c>If-Match</c>, a version uid with <c>version_at_time</c>), the audit inputs (change type, lifecycle state,
    /// committer, description, the contribution audit, even when they break an RM rule), a content uid that does not name
    /// the target, a missing contribution version, a contribution create or update without content, or content of the
    /// wrong kind for the operation. Content that is the right kind but is not acceptable (see
    /// <see cref="Unprocessable"/>) is not Invalid. When planning detects both kinds of error, Invalid wins and lists the
    /// detected ones: the request errors first, then the content errors (a contribution keeps each error's
    /// <c>versions[i]</c> prefix). Planning does not examine everything: an empty contribution returns before its audit and
    /// uids, and a version with an invalid change type skips its remaining audit and content validation. Only errors
    /// detected while planning combine this way. A request error that needs the store (a contribution version whose stored
    /// predecessor is of another kind than its content, a delete of a composition whose latest version is already a
    /// deletion) is found only for a plan without errors, and then alone: when planning detected no request error, next to
    /// a content error the answer is <see cref="Unprocessable"/> and the checks after planning are skipped.
    /// </remarks>
    public sealed record Invalid(IReadOnlyList<string> Errors) : OpenEhrProblem;

    /// <summary>
    /// The request is well formed, but its content (a COMPOSITION, EHR_STATUS or directory FOLDER body) is not acceptable openEHR: it
    /// decoded, but breaks an RM rule (a missing mandatory attribute or a violated invariant, see
    /// <see cref="RmValidator.Validate"/>), names its EHR_STATUS subject with an incomplete external reference, is not of a
    /// registered RM type, or has no canonical JSON form; or a COMPOSITION does not conform to its operational template (it
    /// names no template, the tenant has not provisioned the one it names, or the template validator reports a finding,
    /// an unsupported constraint included); or a directory FOLDER breaks a bound or a directory rule (a <c>/</c> in a
    /// folder name, two sibling folders of one name); or a COMPOSITION update breaks a VERSIONED_COMPOSITION invariant
    /// against the version it follows (another archetype, or a category of the other persistence; checked against the
    /// store after the other checks of the update, see the remarks' phase (c)). HTTP 422 on every endpoint that takes content, except the routes whose
    /// ITS-REST response set lists no 422 (<c>POST /ehr</c>, <c>PUT /ehr/{ehr_id}</c>, <c>PUT /ehr/{ehr_id}/ehr_status</c>,
    /// <c>POST /ehr/{ehr_id}/contribution</c> and the DIRECTORY writes, whose FOLDER breaks a directory bound or rule too),
    /// where the Api answers 400 with the same message and errors;
    /// <paramref name="Errors"/> become the body's <c>errors</c>, by path and rule, never the value: a template finding
    /// reads <c>{path}: {message} ({code})</c>, its message a fixed sentence chosen by its code (never the validator's
    /// text, which can quote the uploaded OPT), its path rendered from RM vocabulary alone (every predicate dropped, and
    /// the list position that follows one; it stops at the first attribute name outside the RM vocabulary, and a
    /// template-level finding is reported at <c>/</c>), and the
    /// template id the content names is not repeated. In a contribution each
    /// error is prefixed with its <c>versions[i]</c>, except a fixed finding at <c>/</c> about the command's own limits
    /// (its findings' number and characters, its distinct templates), which ends the template check. Request errors found while planning take precedence (see
    /// <see cref="Invalid"/>); the template check runs only for a plan without errors, and the checks that need the
    /// store's versions only after it, so content errors are never displaced by them. FHIR <c>$commit</c> also answers
    /// a source it cannot commit with 422 (not admitted, no Patient subject or one on another FHIR server, a resource
    /// associated with another EHR), each a fixed sentence.
    /// </summary>
    public sealed record Unprocessable(IReadOnlyList<string> Errors) : OpenEhrProblem;

    /// <summary>
    /// The server does not support the request: the AQL endpoints answer it when the store executes no AQL at all; the
    /// stored query requests (definition and execution) when the storage does not implement <c>IStoredQueryStore</c>; the
    /// item tag requests when the storage does not implement <c>IItemTagStore</c>; the DIRECTORY requests, and a contribution
    /// with a FOLDER version, when the storage does not implement <c>IFolderStore</c> (its versioned object store, and for the writes its unit of work too); the template replacement and deletion
    /// when the template store does not implement <c>ITemplateLifecycle</c> or the unit of work does not declare
    /// <c>IEnforcesTemplateRevisions</c>; the physical deletes when the unit of work does not implement <c>IPhysicalDelete</c>
    /// or the tenant has no purge key; and the FHIR Connect operations (<c>$toopenehr</c>, <c>$commit</c>, <c>$tofhir</c> and the reload) when the FHIR
    /// integration does not serve the tenant or the tenant has no FHIR Connect engine; FHIR <c>$commit</c> also when the
    /// storage does not enforce the commit preconditions it relies on (its unit of work does not declare
    /// <c>IEnforcesSubjectLinkIdentity</c>); the FHIR failed-receipts listing when the store does not implement
    /// <c>IIngestionReceiptQuery</c>; and the FHIR sync job's run when the storage cannot run it safely, the tenant has no
    /// enabled sync configuration or no FHIR Connect engine. HTTP 501 on every endpoint.
    /// </summary>
    public sealed record NotSupported(string Message) : OpenEhrProblem;

    /// <summary>
    /// The server cannot produce the representation the request asked for: a FLAT or STRUCTURED write of the
    /// composition a simplified-format <c>POST</c> or <c>PUT</c> would commit is refused by the format, or its canonical
    /// XML cannot carry it. It is decided before the commit, so nothing was committed. HTTP 406;
    /// <paramref name="Message"/> is a fixed sentence.
    /// </summary>
    public sealed record NotAcceptable(string Message) : OpenEhrProblem;

    /// <summary>
    /// The server cannot serve the request now for a transient reason, such as the AQL endpoints when the store refuses
    /// to admit another query; the same request may succeed later. HTTP 503 on every endpoint.
    /// </summary>
    public sealed record ServiceUnavailable(string Message) : OpenEhrProblem;

    /// <summary>
    /// The store stopped an AQL query at its time limit. HTTP 408, as ITS-REST defines for a query that exceeds the
    /// server's execution time. Unlike <see cref="ServiceUnavailable"/> it does not invite a prompt retry: the same query
    /// would probably spend the whole limit again.
    /// </summary>
    public sealed record QueryTimeout(string Message) : OpenEhrProblem;

    /// <summary>
    /// The executor refused this query, not AQL execution as a whole. HTTP 400 with one fixed error per
    /// <paramref name="Reason"/> and, when reported by the executor, the unsupported <paramref name="Feature"/>. Never
    /// carries the executor's free-text reason.
    /// </summary>
    public sealed record AqlUnsupported(AqlFeature? Feature, AqlUnsupportedReason Reason = AqlUnsupportedReason.Unspecified)
        : OpenEhrProblem
    {
        /// <summary>The caller-safe error detail when the executor names no kind of construct.</summary>
        public const string Error = "The AQL query uses a construct, value or result size this server cannot execute.";

        /// <summary>
        /// The caller-safe error detail for <see cref="Reason"/>: one fixed sentence per defined member, and
        /// <see cref="Error"/> for any other value.
        /// </summary>
        public string Detail => Reason switch
        {
            AqlUnsupportedReason.Feature =>
                "The AQL query uses a language feature this server does not support.",
            AqlUnsupportedReason.Containment =>
                "The AQL query uses a class expression, containment or version selector in FROM that this server does not support.",
            AqlUnsupportedReason.Predicate =>
                "The AQL query uses a predicate that this server does not support where it stands.",
            AqlUnsupportedReason.Path =>
                "The AQL query uses a path or variable that this server does not support.",
            AqlUnsupportedReason.RepeatedPath =>
                "The AQL query uses a repeated attribute, or a path that can reach several values, where this server supports only a single value.",
            AqlUnsupportedReason.StructuredValue =>
                "The AQL query uses a whole object or structured value in a place where this server supports only scalar values; use a scalar path inside it.",
            AqlUnsupportedReason.Comparison =>
                "The AQL query uses a comparison that this server does not support for these operands.",
            AqlUnsupportedReason.Value =>
                "The AQL query uses a literal or parameter value that is missing, null or not one this server can compare exactly.",
            AqlUnsupportedReason.LikePattern =>
                "The AQL query uses LIKE with a pattern or operand that this server does not support.",
            AqlUnsupportedReason.Function =>
                "The AQL query uses a function with an argument that this server does not support.",
            AqlUnsupportedReason.Aggregate =>
                "The AQL query uses an aggregate function with values or other columns that this server does not support.",
            AqlUnsupportedReason.Ordering =>
                "The AQL query uses ORDER BY or TOP in a way that this server does not support.",
            AqlUnsupportedReason.Negation =>
                "The AQL query combines NOT with another condition on the same repeated element, which is ambiguous; negate the whole conjunction instead.",
            AqlUnsupportedReason.Complexity =>
                "The AQL query is too complex for this server; use fewer values, paths, containments or nested function calls.",
            AqlUnsupportedReason.StoredValue =>
                "The AQL query reaches a stored value that this server cannot compare, order or return exactly.",
            AqlUnsupportedReason.Calculation =>
                "The AQL query calculates a result that is undefined or that this server cannot return exactly.",
            _ => Error,
        };
    }
}
