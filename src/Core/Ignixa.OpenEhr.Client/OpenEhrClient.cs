// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// A typed client for the openEHR REST API 1.1: system options, ADL 1.4 templates, EHR, EHR_STATUS, compositions, the EHR
/// directory, contributions, item tags, ad-hoc AQL and stored queries, and the tenant-admin physical delete.
/// </summary>
/// <remarks>
/// <para>
/// Each call sends exactly one request: no retries, no redirects of its own and no caching. Transport failures and
/// cancellation propagate unchanged. A non-2xx status throws <see cref="OpenEhrApiException"/>, as does a 2xx status
/// or body the endpoint does not define.
/// </para>
/// <para>
/// The client does not own <paramref name="httpClient"/>; its <see cref="HttpClient.BaseAddress"/> is ignored in favour
/// of <paramref name="address"/>. Instances are thread-safe when the <see cref="HttpClient"/> and token provider are.
/// </para>
/// <para>
/// RM objects are sent as canonical JSON or, with <see cref="OpenEhrContentFormat.Xml"/>, canonical XML. Every success body
/// is decoded by the media type the server labels it with, so a server that answers in the other format is still read.
/// </para>
/// </remarks>
/// <param name="httpClient">The transport, typically from <c>IHttpClientFactory</c>.</param>
/// <param name="address">The openEHR base path to call.</param>
/// <param name="accessTokenProvider">
/// Called before every request with the caller's cancellation token; a non-null result is sent as a bearer token and
/// takes precedence over <see cref="HttpClient.DefaultRequestHeaders"/>. A null result adds no <c>Authorization</c>
/// header but does not suppress one either: an <c>Authorization</c> in the <see cref="HttpClient"/>'s
/// <see cref="HttpClient.DefaultRequestHeaders"/>, or one added by a handler in its pipeline, is still sent.
/// A non-null result is refused with <see cref="InvalidOperationException"/>, before anything is sent, when the request
/// URI is not HTTPS, unless <paramref name="allowInsecureCredentialTransport"/> is set.
/// </param>
/// <param name="allowInsecureCredentialTransport">
/// Sends the provider's token over plain HTTP too. For local development or a private network such as a Docker Compose
/// network only: anyone who can observe the traffic can replay the token. It governs only the provider's token; an
/// <c>Authorization</c> header from the <see cref="HttpClient"/>'s default headers or handlers is the caller's and is
/// never inspected.
/// </param>
/// <param name="options">The content format and XML namespace; canonical JSON when null.</param>
public sealed class OpenEhrClient(
    HttpClient httpClient,
    OpenEhrServiceAddress address,
    Func<CancellationToken, ValueTask<string?>>? accessTokenProvider = null,
    bool allowInsecureCredentialTransport = false,
    OpenEhrClientOptions? options = null)
{
    private const string Json = "application/json";
    private const string Xml = "application/xml";
    private const string XmlPreferred = "application/xml, application/json;q=0.1";
    private const string VersionAtTimeFormat = "yyyy'-'MM'-'dd'T'HH':'mm':'ss.FFFFFFFzzz";

    private static readonly HttpStatusCode[] Ok = [HttpStatusCode.OK];
    private static readonly HttpStatusCode[] OkOrNoContent = [HttpStatusCode.OK, HttpStatusCode.NoContent];
    private static readonly HttpStatusCode[] Created = [HttpStatusCode.Created];
    private static readonly HttpStatusCode[] NoContent = [HttpStatusCode.NoContent];
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    private readonly OpenEhrServiceAddress _address = address ?? throw new ArgumentNullException(nameof(address));
    private readonly OpenEhrClientOptions _options = options ?? new OpenEhrClientOptions();

    /// <summary><c>OPTIONS /</c>: the server's conformance description.</summary>
    public Task<OpenEhrResponse<OpenEhrSystemOptions>> GetSystemOptionsAsync(CancellationToken cancellationToken = default)
        => ReadAsync(Request(HttpMethod.Options, string.Empty, Json), Ok, OpenEhrSystemOptions.Parse, cancellationToken);

    /// <summary>
    /// <c>POST /definition/template/adl1.4</c>: uploads an operational template. With <see cref="OpenEhrReturn.Representation"/>
    /// the stored template comes back as XML; with <see cref="OpenEhrReturn.Identifier"/>, its template id.
    /// </summary>
    public Task<OpenEhrWriteResponse<string>> UploadTemplateAsync(string templateXml, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
    {
        ByteArrayContent content = TemplateContent(templateXml);
        HttpRequestMessage request = WriteRequest(HttpMethod.Post, "definition/template/adl1.4", returnPreference, returnPreference == OpenEhrReturn.Representation ? Xml : Json);
        request.Content = content;
        return SendAsync(request, Created, ReadTemplateWrite, cancellationToken);
    }

    /// <summary><c>GET /definition/template/adl1.4</c>: every uploaded ADL 1.4 template.</summary>
    public Task<OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>>> ListTemplatesAsync(CancellationToken cancellationToken = default)
        => ReadAsync(Request(HttpMethod.Get, "definition/template/adl1.4", Json), Ok, OpenEhrTemplateMetadata.ParseList, cancellationToken);

    /// <summary><c>GET /definition/template/adl1.4/{template_id}</c>: the operational template XML.</summary>
    public Task<OpenEhrResponse<string>> GetTemplateAsync(string templateId, CancellationToken cancellationToken = default)
        => SendAsync(
            Request(HttpMethod.Get, "definition/template/adl1.4/" + Segment(templateId, nameof(templateId)), Xml),
            Ok,
            (metadata, body, contentType) => new OpenEhrResponse<string>(metadata, XmlText.Read(body, contentType)),
            cancellationToken);

    /// <summary>
    /// <c>PUT /tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}</c>: replaces an existing template with
    /// <paramref name="templateXml"/>, sent as UTF-8 <c>application/xml; charset=utf-8</c> whatever its XML declaration names. The server answers 200 with the template's metadata; the
    /// OPT must be valid and name <paramref name="templateId"/>, and replacing a template that stored compositions use is a 409
    /// unless the XML is identical.
    /// </summary>
    /// <remarks>
    /// A tenant-admin operation: the server asks for the admin role as well as tenant access, and the client sends only the
    /// caller's token. The route is tenant-qualified, so the client needs an address made with
    /// <see cref="OpenEhrServiceAddress.ForTenant"/>.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="templateId"/> is empty, <c>.</c>, <c>..</c> or holds an unpaired surrogate, or <paramref name="templateXml"/> is not one well-formed
    /// XML document without a DTD. Nothing is sent.
    /// </exception>
    /// <exception cref="InvalidOperationException">The address was made with <see cref="OpenEhrServiceAddress.SingleTenant"/>. Nothing is sent.</exception>
    public Task<OpenEhrResponse<OpenEhrTemplateMetadata>> ReplaceTemplateAsync(string templateId, string templateXml, CancellationToken cancellationToken = default)
    {
        string segment = Segment(templateId, nameof(templateId));
        ByteArrayContent content = TemplateContent(templateXml);
        HttpRequestMessage request = TemplateAdminRequest(HttpMethod.Put, segment);
        request.Content = content;
        return ReadAsync(request, Ok, OpenEhrTemplateMetadata.Parse, cancellationToken);
    }

    /// <summary>
    /// <c>DELETE /tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}</c>: deletes a template and answers 200 with its
    /// metadata. EHRs, compositions and their histories are not deleted; a template that stored compositions use is a 409.
    /// </summary>
    /// <remarks>See <see cref="ReplaceTemplateAsync"/> for the tenant-admin and address requirements.</remarks>
    /// <exception cref="ArgumentException"><paramref name="templateId"/> is empty, <c>.</c>, <c>..</c> or holds an unpaired surrogate. Nothing is sent.</exception>
    /// <exception cref="InvalidOperationException">The address was made with <see cref="OpenEhrServiceAddress.SingleTenant"/>. Nothing is sent.</exception>
    public Task<OpenEhrResponse<OpenEhrTemplateMetadata>> DeleteTemplateAsync(string templateId, CancellationToken cancellationToken = default)
        => ReadAsync(TemplateAdminRequest(HttpMethod.Delete, Segment(templateId, nameof(templateId))), Ok, OpenEhrTemplateMetadata.Parse, cancellationToken);

    /// <summary><c>POST /ehr</c>: creates an EHR, with the server's default EHR_STATUS when <paramref name="ehrStatus"/> is null.</summary>
    /// <exception cref="OpenEhrXmlException">
    /// With <see cref="OpenEhrContentFormat.Xml"/>, <paramref name="ehrStatus"/> cannot be written as canonical XML, for example
    /// because a string holds a control character, which JSON can carry. Nothing is sent. An unpaired surrogate is refused in both formats.
    /// </exception>
    /// <exception cref="OpenEhrJsonException">With <see cref="OpenEhrContentFormat.Json"/>, a string in the RM content with an unpaired surrogate; nothing is sent.</exception>
    public Task<OpenEhrWriteResponse<Ehr>> CreateEhrAsync(EhrStatus? ehrStatus = null, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
        => CreateEhrAsync(HttpMethod.Post, "ehr", ehrStatus, returnPreference, cancellationToken);

    /// <summary><c>PUT /ehr/{ehr_id}</c>: creates an EHR with a client-chosen id.</summary>
    /// <exception cref="OpenEhrXmlException">
    /// With <see cref="OpenEhrContentFormat.Xml"/>, <paramref name="ehrStatus"/> cannot be written as canonical XML, for example
    /// because a string holds a control character, which JSON can carry. Nothing is sent. An unpaired surrogate is refused in both formats.
    /// </exception>
    /// <exception cref="OpenEhrJsonException">With <see cref="OpenEhrContentFormat.Json"/>, a string in the RM content with an unpaired surrogate; nothing is sent.</exception>
    public Task<OpenEhrWriteResponse<Ehr>> CreateEhrWithIdAsync(string ehrId, EhrStatus? ehrStatus = null, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
        => CreateEhrAsync(HttpMethod.Put, EhrPath(ehrId), ehrStatus, returnPreference, cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}</c>.</summary>
    public Task<OpenEhrResponse<Ehr>> GetEhrAsync(string ehrId, CancellationToken cancellationToken = default)
        => GetRmAsync<Ehr>(EhrPath(ehrId), cancellationToken);

    /// <summary><c>GET /ehr?subject_id=&amp;subject_namespace=</c>: the EHR of a subject.</summary>
    /// <exception cref="ArgumentException">An argument holds an unpaired surrogate, which escaping would send as U+FFFD. Nothing is sent.</exception>
    public Task<OpenEhrResponse<Ehr>> GetEhrBySubjectAsync(string subjectId, string subjectNamespace, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjectId);
        ArgumentNullException.ThrowIfNull(subjectNamespace);
        string id = Uri.EscapeDataString(Utf8Text.RequireValid(subjectId, nameof(subjectId)));
        string ns = Uri.EscapeDataString(Utf8Text.RequireValid(subjectNamespace, nameof(subjectNamespace)));
        return GetRmAsync<Ehr>($"ehr?subject_id={id}&subject_namespace={ns}", cancellationToken);
    }

    /// <summary><c>GET /ehr/{ehr_id}/ehr_status</c>: the latest EHR_STATUS, or the one current at <paramref name="versionAtTime"/>.</summary>
    public Task<OpenEhrResponse<EhrStatus>> GetEhrStatusAsync(string ehrId, DateTimeOffset? versionAtTime = null, CancellationToken cancellationToken = default)
        => GetRmAsync<EhrStatus>(EhrPath(ehrId) + "/ehr_status" + VersionAtTime(versionAtTime), cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}/ehr_status/{version_uid}</c>.</summary>
    public Task<OpenEhrResponse<EhrStatus>> GetEhrStatusByVersionAsync(string ehrId, string versionUid, CancellationToken cancellationToken = default)
        => GetRmAsync<EhrStatus>(EhrPath(ehrId) + "/ehr_status/" + Segment(versionUid, nameof(versionUid)), cancellationToken);

    /// <summary><c>PUT /ehr/{ehr_id}/ehr_status</c> with <c>If-Match: "{precedingVersionUid}"</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="precedingVersionUid"/> is not an <c>OBJECT_VERSION_ID</c>.</exception>
    /// <exception cref="OpenEhrXmlException">
    /// With <see cref="OpenEhrContentFormat.Xml"/>, <paramref name="ehrStatus"/> cannot be written as canonical XML, for example
    /// because a string holds a control character, which JSON can carry. Nothing is sent. An unpaired surrogate is refused in both formats.
    /// </exception>
    /// <exception cref="OpenEhrJsonException">With <see cref="OpenEhrContentFormat.Json"/>, a string in the RM content with an unpaired surrogate; nothing is sent.</exception>
    public Task<OpenEhrWriteResponse<EhrStatus>> UpdateEhrStatusAsync(string ehrId, string precedingVersionUid, EhrStatus ehrStatus, OpenEhrCommitMetadata? commit = null, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ehrStatus);
        HttpRequestMessage request = WriteRequest(HttpMethod.Put, EhrPath(ehrId) + "/ehr_status", returnPreference, RmWriteAccept(returnPreference));
        IfMatch(request, precedingVersionUid);
        Commit(request, commit);
        request.Content = RmContent(ehrStatus);
        return SendAsync(request, OkOrNoContent, ReadRmWrite<EhrStatus>, cancellationToken);
    }

    /// <summary><c>GET /ehr/{ehr_id}/versioned_ehr_status</c>.</summary>
    public Task<OpenEhrResponse<VersionedEhrStatus>> GetVersionedEhrStatusAsync(string ehrId, CancellationToken cancellationToken = default)
        => GetRmAsync<VersionedEhrStatus>(EhrPath(ehrId) + "/versioned_ehr_status", cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}/versioned_ehr_status/revision_history</c>.</summary>
    public Task<OpenEhrResponse<RevisionHistory>> GetEhrStatusRevisionHistoryAsync(string ehrId, CancellationToken cancellationToken = default)
        => GetRmAsync<RevisionHistory>(EhrPath(ehrId) + "/versioned_ehr_status/revision_history", cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}/versioned_ehr_status/version</c>: the latest version, or the one current at <paramref name="versionAtTime"/>.</summary>
    public Task<OpenEhrResponse<Version<EhrStatus>>> GetEhrStatusVersionAsync(string ehrId, DateTimeOffset? versionAtTime = null, CancellationToken cancellationToken = default)
        => GetRmAsync<Version<EhrStatus>>(EhrPath(ehrId) + "/versioned_ehr_status/version" + VersionAtTime(versionAtTime), cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}/versioned_ehr_status/version/{version_uid}</c>.</summary>
    public Task<OpenEhrResponse<Version<EhrStatus>>> GetEhrStatusVersionByIdAsync(string ehrId, string versionUid, CancellationToken cancellationToken = default)
        => GetRmAsync<Version<EhrStatus>>(EhrPath(ehrId) + "/versioned_ehr_status/version/" + Segment(versionUid, nameof(versionUid)), cancellationToken);

    /// <summary><c>POST /ehr/{ehr_id}/composition</c>.</summary>
    /// <exception cref="OpenEhrXmlException">
    /// With <see cref="OpenEhrContentFormat.Xml"/>, <paramref name="composition"/> cannot be written as canonical XML, for example
    /// because a string holds a control character, which JSON can carry. Nothing is sent. An unpaired surrogate is refused in both formats.
    /// </exception>
    /// <exception cref="OpenEhrJsonException">With <see cref="OpenEhrContentFormat.Json"/>, a string in the RM content with an unpaired surrogate; nothing is sent.</exception>
    public Task<OpenEhrWriteResponse<Composition>> CreateCompositionAsync(string ehrId, Composition composition, OpenEhrCommitMetadata? commit = null, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(composition);
        HttpRequestMessage request = WriteRequest(HttpMethod.Post, EhrPath(ehrId) + "/composition", returnPreference, RmWriteAccept(returnPreference));
        Commit(request, commit);
        request.Content = RmContent(composition);
        return SendAsync(request, Created, ReadRmWrite<Composition>, cancellationToken);
    }

    /// <summary>
    /// <c>GET /ehr/{ehr_id}/composition/{uid_based_id}</c>: a version uid reads that version; a versioned object uid reads
    /// the latest, or the one current at <paramref name="versionAtTime"/>. <see cref="OpenEhrResponse{T}.Value"/> is null
    /// when the server answers 204 because the composition was deleted.
    /// </summary>
    public Task<OpenEhrResponse<Composition?>> GetCompositionAsync(string ehrId, string uidBasedId, DateTimeOffset? versionAtTime = null, CancellationToken cancellationToken = default)
        => SendAsync(
            Request(HttpMethod.Get, EhrPath(ehrId) + "/composition/" + Segment(uidBasedId, nameof(uidBasedId)) + VersionAtTime(versionAtTime), RmAccept()),
            OkOrNoContent,
            (metadata, body, contentType) => new OpenEhrResponse<Composition?>(metadata, metadata.StatusCode == HttpStatusCode.NoContent ? null : ReadRm<Composition>(body, contentType)),
            cancellationToken);

    /// <summary><c>PUT /ehr/{ehr_id}/composition/{versioned_object_uid}</c> with <c>If-Match: "{precedingVersionUid}"</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="precedingVersionUid"/> is not an <c>OBJECT_VERSION_ID</c>.</exception>
    /// <exception cref="OpenEhrXmlException">
    /// With <see cref="OpenEhrContentFormat.Xml"/>, <paramref name="composition"/> cannot be written as canonical XML, for example
    /// because a string holds a control character, which JSON can carry. Nothing is sent. An unpaired surrogate is refused in both formats.
    /// </exception>
    /// <exception cref="OpenEhrJsonException">With <see cref="OpenEhrContentFormat.Json"/>, a string in the RM content with an unpaired surrogate; nothing is sent.</exception>
    public Task<OpenEhrWriteResponse<Composition>> UpdateCompositionAsync(string ehrId, string versionedObjectUid, string precedingVersionUid, Composition composition, OpenEhrCommitMetadata? commit = null, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(composition);
        HttpRequestMessage request = WriteRequest(HttpMethod.Put, EhrPath(ehrId) + "/composition/" + Segment(versionedObjectUid, nameof(versionedObjectUid)), returnPreference, RmWriteAccept(returnPreference));
        IfMatch(request, precedingVersionUid);
        Commit(request, commit);
        request.Content = RmContent(composition);
        return SendAsync(request, OkOrNoContent, ReadRmWrite<Composition>, cancellationToken);
    }

    /// <summary><c>DELETE /ehr/{ehr_id}/composition/{preceding_version_uid}</c>: logically deletes the composition.</summary>
    public Task<OpenEhrResponse> DeleteCompositionAsync(string ehrId, string precedingVersionUid, OpenEhrCommitMetadata? commit = null, CancellationToken cancellationToken = default)
    {
        HttpRequestMessage request = Request(HttpMethod.Delete, EhrPath(ehrId) + "/composition/" + Segment(precedingVersionUid, nameof(precedingVersionUid)), Json);
        Commit(request, commit);
        return SendAsync(request, NoContent, (metadata, _, _) => metadata, cancellationToken);
    }

    /// <summary><c>GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}</c>.</summary>
    public Task<OpenEhrResponse<VersionedComposition>> GetVersionedCompositionAsync(string ehrId, string versionedObjectUid, CancellationToken cancellationToken = default)
        => GetRmAsync<VersionedComposition>(VersionedCompositionPath(ehrId, versionedObjectUid), cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/revision_history</c>.</summary>
    public Task<OpenEhrResponse<RevisionHistory>> GetCompositionRevisionHistoryAsync(string ehrId, string versionedObjectUid, CancellationToken cancellationToken = default)
        => GetRmAsync<RevisionHistory>(VersionedCompositionPath(ehrId, versionedObjectUid) + "/revision_history", cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/version</c>: the latest version, or the one current at <paramref name="versionAtTime"/>.</summary>
    public Task<OpenEhrResponse<Version<Composition>>> GetCompositionVersionAsync(string ehrId, string versionedObjectUid, DateTimeOffset? versionAtTime = null, CancellationToken cancellationToken = default)
        => GetRmAsync<Version<Composition>>(VersionedCompositionPath(ehrId, versionedObjectUid) + "/version" + VersionAtTime(versionAtTime), cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/version/{version_uid}</c>.</summary>
    public Task<OpenEhrResponse<Version<Composition>>> GetCompositionVersionByIdAsync(string ehrId, string versionedObjectUid, string versionUid, CancellationToken cancellationToken = default)
        => GetRmAsync<Version<Composition>>(VersionedCompositionPath(ehrId, versionedObjectUid) + "/version/" + Segment(versionUid, nameof(versionUid)), cancellationToken);

    /// <summary><c>POST /ehr/{ehr_id}/contribution</c>: commits every version of <paramref name="contribution"/> atomically.</summary>
    /// <exception cref="ArgumentException">
    /// A delete made by <see cref="OpenEhrUpdateVersion.Delete"/> no longer has change type 523 and lifecycle state 523 in the
    /// <c>openehr</c> terminology, because the caller changed the codes of its RM objects after making it. Nothing is sent.
    /// </exception>
    /// <exception cref="OpenEhrJsonException">A string in a version's RM content with an unpaired surrogate (the contribution body is always JSON); nothing is sent.</exception>
    public Task<OpenEhrWriteResponse<Contribution>> CreateContributionAsync(string ehrId, OpenEhrNewContribution contribution, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contribution);
        HttpRequestMessage request = WriteRequest(HttpMethod.Post, EhrPath(ehrId) + "/contribution", returnPreference, RmWriteAccept(returnPreference));
        request.Content = JsonContent(contribution.WriteTo);
        return SendAsync(request, Created, ReadRmWrite<Contribution>, cancellationToken);
    }

    /// <summary><c>GET /ehr/{ehr_id}/contribution/{contribution_uid}</c>.</summary>
    public Task<OpenEhrResponse<Contribution>> GetContributionAsync(string ehrId, string contributionUid, CancellationToken cancellationToken = default)
        => GetRmAsync<Contribution>(EhrPath(ehrId) + "/contribution/" + Segment(contributionUid, nameof(contributionUid)), cancellationToken);

    /// <summary>
    /// <c>POST /ehr/{ehr_id}/directory</c>: creates the EHR's directory, its root FOLDER. An EHR has one directory for good: the
    /// server answers 409 when it already has one, even a deleted one (restore it with <see cref="UpdateDirectoryAsync"/>).
    /// The server answers 201 only.
    /// </summary>
    /// <exception cref="OpenEhrXmlException">
    /// With <see cref="OpenEhrContentFormat.Xml"/>, <paramref name="folder"/> cannot be written as canonical XML, for example
    /// because a string holds a control character, which JSON can carry. Nothing is sent. An unpaired surrogate is refused in both formats.
    /// </exception>
    /// <exception cref="OpenEhrJsonException">With <see cref="OpenEhrContentFormat.Json"/>, a string in the RM content with an unpaired surrogate; nothing is sent.</exception>
    public Task<OpenEhrWriteResponse<Folder>> CreateDirectoryAsync(string ehrId, Folder folder, OpenEhrCommitMetadata? commit = null, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        HttpRequestMessage request = WriteRequest(HttpMethod.Post, DirectoryPath(ehrId), returnPreference, RmWriteAccept(returnPreference));
        Commit(request, commit);
        request.Content = RmContent(folder);
        return SendAsync(request, Created, ReadRmWrite<Folder>, cancellationToken);
    }

    /// <summary>
    /// <c>PUT /ehr/{ehr_id}/directory</c> with <c>If-Match: "{precedingVersionUid}"</c>: commits a new version of the directory.
    /// The server answers 204 under <see cref="OpenEhrReturn.Minimal"/> and 200 otherwise. To restore a deleted directory, pass the
    /// deletion version's uid (the <see cref="OpenEhrResponse.ETag"/> of <see cref="DeleteDirectoryAsync"/>) as
    /// <paramref name="precedingVersionUid"/>; a stale value is a 412 whose <see cref="OpenEhrApiException.ETag"/> is the latest.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="precedingVersionUid"/> is not an <c>OBJECT_VERSION_ID</c>. Nothing is sent.</exception>
    /// <exception cref="OpenEhrXmlException">
    /// With <see cref="OpenEhrContentFormat.Xml"/>, <paramref name="folder"/> cannot be written as canonical XML, for example
    /// because a string holds a control character, which JSON can carry. Nothing is sent. An unpaired surrogate is refused in both formats.
    /// </exception>
    /// <exception cref="OpenEhrJsonException">With <see cref="OpenEhrContentFormat.Json"/>, a string in the RM content with an unpaired surrogate; nothing is sent.</exception>
    public Task<OpenEhrWriteResponse<Folder>> UpdateDirectoryAsync(string ehrId, string precedingVersionUid, Folder folder, OpenEhrCommitMetadata? commit = null, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        HttpRequestMessage request = WriteRequest(HttpMethod.Put, DirectoryPath(ehrId), returnPreference, RmWriteAccept(returnPreference));
        IfMatch(request, precedingVersionUid);
        Commit(request, commit);
        request.Content = RmContent(folder);
        return SendAsync(request, OkOrNoContent, ReadRmWrite<Folder>, cancellationToken);
    }

    /// <summary>
    /// <c>DELETE /ehr/{ehr_id}/directory</c> with <c>If-Match: "{precedingVersionUid}"</c>: logically deletes the directory by
    /// committing a deletion version, whose uid is the <see cref="OpenEhrResponse.ETag"/> of the 204. Like
    /// <see cref="DeleteCompositionAsync"/> it sends no <c>Prefer</c>, because a delete has no body.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="precedingVersionUid"/> is not an <c>OBJECT_VERSION_ID</c>. Nothing is sent.</exception>
    public Task<OpenEhrResponse> DeleteDirectoryAsync(string ehrId, string precedingVersionUid, OpenEhrCommitMetadata? commit = null, CancellationToken cancellationToken = default)
    {
        HttpRequestMessage request = Request(HttpMethod.Delete, DirectoryPath(ehrId), Json);
        IfMatch(request, precedingVersionUid);
        Commit(request, commit);
        return SendAsync(request, NoContent, (metadata, _, _) => metadata, cancellationToken);
    }

    /// <summary>
    /// <c>GET /ehr/{ehr_id}/directory[?version_at_time=&amp;path=]</c>: the latest version of the directory, or the one current at
    /// <paramref name="versionAtTime"/>. <see cref="OpenEhrResponse{T}.Value"/> is null when the server answers 204 because the
    /// selected version is a deletion, even when <paramref name="path"/> is set.
    /// </summary>
    /// <param name="path">
    /// A slash-separated folder path sent verbatim as the <c>path</c> query value; the server owns its grammar and limits. Null or
    /// empty is not sent, which selects the root.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="ehrId"/> is empty, <c>.</c> or <c>..</c>, or it or <paramref name="path"/> holds an unpaired surrogate. Nothing is sent.</exception>
    public Task<OpenEhrResponse<Folder?>> GetDirectoryAsync(string ehrId, string? path = null, DateTimeOffset? versionAtTime = null, CancellationToken cancellationToken = default)
        => SendAsync(
            Request(HttpMethod.Get, DirectoryPath(ehrId) + DirectoryQuery(versionAtTime, path), RmAccept()),
            OkOrNoContent,
            (metadata, body, contentType) => new OpenEhrResponse<Folder?>(metadata, metadata.StatusCode == HttpStatusCode.NoContent ? null : ReadRm<Folder>(body, contentType)),
            cancellationToken);

    /// <summary>
    /// <c>GET /ehr/{ehr_id}/directory/{version_uid}[?path=]</c>: one exact version of the directory. The server answers 200 only;
    /// a deleted version is a 404.
    /// </summary>
    /// <param name="path">As for <see cref="GetDirectoryAsync"/>.</param>
    /// <exception cref="ArgumentException">An identifier is empty, <c>.</c> or <c>..</c>, or it or <paramref name="path"/> holds an unpaired surrogate. Nothing is sent.</exception>
    public Task<OpenEhrResponse<Folder>> GetDirectoryByVersionAsync(string ehrId, string versionUid, string? path = null, CancellationToken cancellationToken = default)
        => GetRmAsync<Folder>(DirectoryPath(ehrId) + "/" + Segment(versionUid, nameof(versionUid)) + DirectoryQuery(null, path), cancellationToken);

    /// <summary>
    /// <c>DELETE /tenant/{tenantId}/admin/ehr/{ehr_id}?reason=</c>: physically deletes the EHR with its data and version history.
    /// It is irreversible and, unlike the logical deletes, leaves no version behind. The server answers 204 only.
    /// </summary>
    /// <remarks>
    /// A tenant-admin operation, like <see cref="ReplaceTemplateAsync"/>: the client sends only the caller's token and the address
    /// must come from <see cref="OpenEhrServiceAddress.ForTenant"/>. A repeat of a completed purge is also 204, so after a
    /// transport failure, whose outcome is unknown, the call can safely be repeated. The <c>reason</c> is always sent explicitly.
    /// <paramref name="ehrId"/> must be the EHR's UUID, which is how the server reads it; this also keeps <c>all</c>, the
    /// server's bulk-purge route at the same address, out of reach of the client.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason"/> is not a defined value. Nothing is sent.</exception>
    /// <exception cref="ArgumentException"><paramref name="ehrId"/> is not a UUID in its canonical hyphenated form. Nothing is sent.</exception>
    /// <exception cref="InvalidOperationException">The address was made with <see cref="OpenEhrServiceAddress.SingleTenant"/>. Nothing is sent.</exception>
    public Task<OpenEhrResponse> PurgeEhrAsync(string ehrId, OpenEhrPurgeReason reason = OpenEhrPurgeReason.GdprErasure, CancellationToken cancellationToken = default)
        => SendAsync(AdminEhrRequest(PurgeEhrSegment(ehrId), reason), NoContent, (metadata, _, _) => metadata, cancellationToken);

    /// <summary>
    /// <c>DELETE /tenant/{tenantId}/admin/ehr/{ehr_id}/composition/{uid}?reason=</c>: physically deletes one composition and its
    /// history. <paramref name="versionedObjectUid"/> is the versioned object's UUID, not a version uid. Irreversible; see
    /// <see cref="PurgeEhrAsync"/> for the admin, address and repeat rules.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason"/> is not a defined value. Nothing is sent.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="ehrId"/> or <paramref name="versionedObjectUid"/> is not a UUID in its canonical hyphenated form, as a
    /// version uid is not. Nothing is sent.
    /// </exception>
    /// <exception cref="InvalidOperationException">The address was made with <see cref="OpenEhrServiceAddress.SingleTenant"/>. Nothing is sent.</exception>
    public Task<OpenEhrResponse> PurgeCompositionAsync(string ehrId, string versionedObjectUid, OpenEhrPurgeReason reason = OpenEhrPurgeReason.GdprErasure, CancellationToken cancellationToken = default)
    {
        string path = PurgeEhrSegment(ehrId) + "/composition/" + CanonicalUuid(versionedObjectUid, nameof(versionedObjectUid), "versioned object uid");
        return SendAsync(AdminEhrRequest(path, reason), NoContent, (metadata, _, _) => metadata, cancellationToken);
    }

    /// <summary><c>POST /query/aql</c>: runs an ad-hoc query, scoped by the <c>openehr-ehr-id</c> header when <see cref="OpenEhrAqlQuery.EhrId"/> is set.</summary>
    /// <exception cref="ArgumentException">A parameter name or string value holds an unpaired surrogate, or a parameter has an empty name. Nothing is sent.</exception>
    public Task<OpenEhrResponse<OpenEhrResultSet>> ExecuteAqlAsync(OpenEhrAqlQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ByteArrayContent content = JsonContent(query.WriteTo);
        HttpRequestMessage request = Request(HttpMethod.Post, "query/aql", Json);
        EhrIdHeader(request, query.EhrId);
        request.Content = content;
        return ReadAsync(request, Ok, OpenEhrResultSet.Parse, cancellationToken);
    }

    /// <summary><c>GET /query/aql</c>: runs an ad-hoc query with everything in the query string.</summary>
    /// <exception cref="ArgumentException">A parameter is named <c>q</c>, <c>ehr_id</c>, <c>offset</c> or <c>fetch</c>, in any case, has an empty name, or has a name that differs from another's only by case, or a name or string value holds an unpaired surrogate.</exception>
    public Task<OpenEhrResponse<OpenEhrResultSet>> ExecuteAqlWithGetAsync(OpenEhrAqlQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return ReadAsync(Request(HttpMethod.Get, "query/aql" + query.ToQueryString(), Json), Ok, OpenEhrResultSet.Parse, cancellationToken);
    }

    /// <summary>
    /// <c>PUT /definition/query/{name}[/{version}]?query_type=AQL</c>: stores <paramref name="aql"/> as a stored query, sent as
    /// UTF-8 <c>text/plain</c>. The server answers a bodyless 200 whose <c>Location</c> names the version it assigned, which is
    /// the given <paramref name="version"/>, or the next one when that is null or partial; a version that exists is a 409.
    /// </summary>
    /// <remarks>
    /// <see cref="OpenEhrResponse.Location"/> is exposed on this 200. <see cref="OpenEhrStoredQueryVersion"/> names the assigned
    /// version only when that <c>Location</c>, resolved against the request URI, is this client's own
    /// <c>{address}definition/query/{name}/{version}</c> with exactly one segment after the name; otherwise its properties are null.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="qualifiedName"/> or <paramref name="version"/> is blank, <c>.</c>, <c>..</c> or holds an unpaired surrogate, or <paramref name="aql"/>
    /// is blank or cannot be encoded as UTF-8 (an unpaired surrogate). Nothing is sent.
    /// </exception>
    public Task<OpenEhrResponse<OpenEhrStoredQueryVersion>> StoreQueryAsync(string qualifiedName, string aql, string? version = null, CancellationToken cancellationToken = default)
    {
        string path = "definition/query/" + PathSegment.EscapeNonBlank(qualifiedName, nameof(qualifiedName));
        if (version is not null)
        {
            path += "/" + PathSegment.EscapeNonBlank(version, nameof(version));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(aql);
        byte[] body;
        try
        {
            body = Utf8Text.Strict.GetBytes(aql);
        }
        catch (EncoderFallbackException)
        {
            // Not quoted: the query text can carry patient identifiers.
            throw new ArgumentException("The query is not valid Unicode: it holds an unpaired surrogate.", nameof(aql));
        }

        HttpRequestMessage request = Request(HttpMethod.Put, path + "?query_type=AQL", Json);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("text/plain") { CharSet = "utf-8" };
        return SendAsync(
            request,
            Ok,
            (metadata, _, _) => new OpenEhrResponse<OpenEhrStoredQueryVersion>(metadata, OpenEhrStoredQueryVersion.FromLocation(metadata.Location, _address.BaseUri, qualifiedName)),
            cancellationToken,
            locationOnOk: true);
    }

    /// <summary>
    /// <c>GET /definition/query[/{name_pattern}]</c>: every stored version, or those the server matches to
    /// <paramref name="namePattern"/>, sent as one path segment.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="namePattern"/> is blank, <c>.</c>, <c>..</c> or holds an unpaired surrogate.</exception>
    public Task<OpenEhrResponse<IReadOnlyList<OpenEhrStoredQuery>>> ListStoredQueriesAsync(string? namePattern = null, CancellationToken cancellationToken = default)
        => ReadAsync(
            Request(HttpMethod.Get, "definition/query" + (namePattern is null ? string.Empty : "/" + PathSegment.EscapeNonBlank(namePattern, nameof(namePattern))), Json),
            Ok,
            OpenEhrStoredQuery.ParseList,
            cancellationToken);

    /// <summary>
    /// <c>GET /definition/query/{name}/{version}</c>: one definition. A partial <paramref name="version"/> (<c>1</c>, <c>1.2</c>)
    /// resolves to the highest match, and <see cref="OpenEhrStoredQuery.Version"/> names the one found.
    /// </summary>
    /// <exception cref="ArgumentException">An argument is blank, <c>.</c>, <c>..</c> or holds an unpaired surrogate.</exception>
    public Task<OpenEhrResponse<OpenEhrStoredQuery>> GetStoredQueryAsync(string qualifiedName, string version, CancellationToken cancellationToken = default)
        => ReadAsync(
            Request(HttpMethod.Get, "definition/query/" + PathSegment.EscapeNonBlank(qualifiedName, nameof(qualifiedName)) + "/" + PathSegment.EscapeNonBlank(version, nameof(version)), Json),
            Ok,
            OpenEhrStoredQuery.Parse,
            cancellationToken);

    /// <summary>
    /// <c>POST /query/{name}[/{version}]</c>: runs a stored query, scoped by the <c>openehr-ehr-id</c> header when
    /// <see cref="OpenEhrStoredQueryRequest.EhrId"/> is set. The server requires <c>offset</c>, <c>fetch</c> and
    /// <c>query_parameters</c>, so an unset offset is sent as 0 and no parameters as an empty object.
    /// </summary>
    /// <exception cref="ArgumentException">The <see cref="OpenEhrStoredQueryRequest.Fetch"/> is not set, a parameter has an empty name, a parameter name or string value holds an unpaired surrogate, or the name is <c>aql</c> without a version; use GET to leave fetch to the server.</exception>
    public Task<OpenEhrResponse<OpenEhrResultSet>> ExecuteStoredQueryAsync(OpenEhrStoredQueryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ByteArrayContent content = JsonContent(request.WriteTo);
        HttpRequestMessage message = Request(HttpMethod.Post, request.ToPath(), Json);
        EhrIdHeader(message, request.EhrId);
        message.Content = content;
        return ReadAsync(message, Ok, OpenEhrResultSet.Parse, cancellationToken);
    }

    /// <summary><c>GET /query/{name}[/{version}]</c>: runs a stored query with everything in the query string.</summary>
    /// <exception cref="ArgumentException">A parameter is named <c>q</c>, <c>ehr_id</c>, <c>offset</c> or <c>fetch</c>, in any case, has an empty name, or has a name that differs from another's only by case, a name or string value holds an unpaired surrogate, or the name is <c>aql</c> without a version.</exception>
    public Task<OpenEhrResponse<OpenEhrResultSet>> ExecuteStoredQueryWithGetAsync(OpenEhrStoredQueryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReadAsync(Request(HttpMethod.Get, request.ToPath() + request.ToQueryString(), Json), Ok, OpenEhrResultSet.Parse, cancellationToken);
    }

    /// <summary>
    /// <c>GET /ehr/{ehr_id}/tags[?tag_key=&amp;tag_value=&amp;tag_target_path=]</c>: the EHR's item tags across every target. The filters
    /// are exact matches and combine; one that is null or empty is not sent (the server treats an empty filter as absent).
    /// </summary>
    /// <remarks>
    /// Item tags are JSON only, in either <see cref="OpenEhrContentFormat"/>. The server answers 501 when its storage has no item tags.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="ehrId"/> is empty, <c>.</c>, <c>..</c> or holds an unpaired surrogate, or a filter holds an unpaired surrogate. Nothing is sent.</exception>
    public Task<OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>>> ListEhrTagsAsync(string ehrId, string? key = null, string? value = null, string? targetPath = null, CancellationToken cancellationToken = default)
        => ReadAsync(Request(HttpMethod.Get, EhrPath(ehrId) + "/tags" + TagFilters(key, value, targetPath), Json), Ok, OpenEhrItemTag.ParseList, cancellationToken);

    /// <summary>
    /// <c>GET /ehr/{ehr_id}/composition/{uid_based_id}/tags</c>: the tags on a composition. A versioned object uid and a version
    /// uid address separate lists; a composition with no tags has an empty one.
    /// </summary>
    public Task<OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>>> GetCompositionTagsAsync(string ehrId, string uidBasedId, CancellationToken cancellationToken = default)
        => GetTagsAsync("composition", ehrId, uidBasedId, cancellationToken);

    /// <summary>
    /// <c>PUT /ehr/{ehr_id}/composition/{uid_based_id}/tags</c>: replaces the whole list of tags on a composition; an empty
    /// <paramref name="tags"/> clears it. No <c>If-Match</c> is sent: the server defines none for tags. The server answers 204, or
    /// with <see cref="OpenEhrReturn.Representation"/> 200 with the stored tags as <see cref="OpenEhrWriteResponse{T}.Representation"/>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="tags"/> holds a null element or a string that is not valid Unicode, or <paramref name="returnPreference"/> is
    /// <see cref="OpenEhrReturn.Identifier"/>, which the server does not define for tags. Nothing is sent.
    /// </exception>
    public Task<OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>>> SetCompositionTagsAsync(string ehrId, string uidBasedId, IReadOnlyList<OpenEhrItemTagUpdate> tags, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
        => SetTagsAsync("composition", ehrId, uidBasedId, tags, returnPreference, cancellationToken);

    /// <summary>
    /// <c>DELETE /ehr/{ehr_id}/composition/{uid_based_id}/tags/{key}</c>: removes every tag with exactly this key from the composition,
    /// whatever its target path, and answers 204. The server answers 404 when there is none, and refuses with 400 a key that holds
    /// a <c>/</c> or a literal <c>%2F</c>, which a path segment cannot carry; <see cref="SetCompositionTagsAsync"/> can still remove those.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> is empty, <c>.</c> or <c>..</c>, or holds an unpaired surrogate. Nothing is sent.</exception>
    public Task<OpenEhrResponse> DeleteCompositionTagsAsync(string ehrId, string uidBasedId, string key, CancellationToken cancellationToken = default)
        => DeleteTagsAsync("composition", ehrId, uidBasedId, key, cancellationToken);

    /// <summary><c>GET /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags</c>: the tags on an EHR_STATUS; see <see cref="GetCompositionTagsAsync"/>.</summary>
    public Task<OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>>> GetEhrStatusTagsAsync(string ehrId, string uidBasedId, CancellationToken cancellationToken = default)
        => GetTagsAsync("ehr_status", ehrId, uidBasedId, cancellationToken);

    /// <summary><c>PUT /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags</c>: replaces the whole list of tags on an EHR_STATUS; see <see cref="SetCompositionTagsAsync"/>.</summary>
    /// <exception cref="ArgumentException">See <see cref="SetCompositionTagsAsync"/>.</exception>
    public Task<OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>>> SetEhrStatusTagsAsync(string ehrId, string uidBasedId, IReadOnlyList<OpenEhrItemTagUpdate> tags, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal, CancellationToken cancellationToken = default)
        => SetTagsAsync("ehr_status", ehrId, uidBasedId, tags, returnPreference, cancellationToken);

    /// <summary><c>DELETE /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags/{key}</c>: removes every tag with exactly this key from the EHR_STATUS; see <see cref="DeleteCompositionTagsAsync"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> is empty, <c>.</c> or <c>..</c>, or holds an unpaired surrogate. Nothing is sent.</exception>
    public Task<OpenEhrResponse> DeleteEhrStatusTagsAsync(string ehrId, string uidBasedId, string key, CancellationToken cancellationToken = default)
        => DeleteTagsAsync("ehr_status", ehrId, uidBasedId, key, cancellationToken);

    private Task<OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>>> GetTagsAsync(string target, string ehrId, string uidBasedId, CancellationToken cancellationToken)
        => ReadAsync(Request(HttpMethod.Get, TagsPath(target, ehrId, uidBasedId), Json), Ok, OpenEhrItemTag.ParseList, cancellationToken);

    // The Accept is JSON in either format: the tag routes have no XML form. It is only checked for return=representation.
    private Task<OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>>> SetTagsAsync(string target, string ehrId, string uidBasedId, IReadOnlyList<OpenEhrItemTagUpdate> tags, OpenEhrReturn returnPreference, CancellationToken cancellationToken)
    {
        string path = TagsPath(target, ehrId, uidBasedId);
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Contains(null!))
        {
            throw new ArgumentException("The tags cannot hold a null element.", nameof(tags));
        }

        if (returnPreference == OpenEhrReturn.Identifier)
        {
            throw new ArgumentException("The server defines no identifier for item tags; use Minimal or Representation.", nameof(returnPreference));
        }

        ByteArrayContent content = JsonContent(writer =>
        {
            writer.WriteStartArray();
            foreach (OpenEhrItemTagUpdate tag in tags)
            {
                tag.WriteTo(writer);
            }

            writer.WriteEndArray();
        });
        HttpRequestMessage request = WriteRequest(HttpMethod.Put, path, returnPreference, Json);
        request.Content = content;
        return SendAsync(request, OkOrNoContent, ReadTagsWrite, cancellationToken);
    }

    private Task<OpenEhrResponse> DeleteTagsAsync(string target, string ehrId, string uidBasedId, string key, CancellationToken cancellationToken)
    {
        string path = TagsPath(target, ehrId, uidBasedId) + "/" + Segment(key, nameof(key));
        return SendAsync(Request(HttpMethod.Delete, path, Json), NoContent, (metadata, _, _) => metadata, cancellationToken);
    }

    private static string TagsPath(string target, string ehrId, string uidBasedId)
        => EhrPath(ehrId) + "/" + target + "/" + Segment(uidBasedId, nameof(uidBasedId)) + "/tags";

    // An empty filter is left out like a null one: the server treats it as absent. Each is checked for unpaired surrogates
    // first, which escaping would send as U+FFFD, a different filter.
    private static string TagFilters(string? key, string? value, string? targetPath)
    {
        List<string> filters = [];
        AddFilter(filters, "tag_key", key, nameof(key));
        AddFilter(filters, "tag_value", value, nameof(value));
        AddFilter(filters, "tag_target_path", targetPath, nameof(targetPath));
        return filters.Count == 0 ? string.Empty : "?" + string.Join('&', filters);
    }

    private static void AddFilter(List<string> filters, string name, string? value, string paramName)
    {
        if (!string.IsNullOrEmpty(value))
        {
            filters.Add(name + "=" + Uri.EscapeDataString(Utf8Text.RequireValid(value, paramName)));
        }
    }

    // A tag write answers 204, or 200 with the stored tags under return=representation.
    private static OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>> ReadTagsWrite(OpenEhrResponse metadata, byte[] body, MediaTypeHeaderValue? contentType)
        => new(metadata, body.Length == 0 ? null : ResponseBody.ReadJson(body, contentType, OpenEhrItemTag.ParseList), null);

    private static void EhrIdHeader(HttpRequestMessage request, string? ehrId)
    {
        if (ehrId is not null)
        {
            request.Headers.TryAddWithoutValidation("openehr-ehr-id", ehrId);
        }
    }

    private static string EhrPath(string ehrId) => "ehr/" + Segment(ehrId, nameof(ehrId));

    private static string DirectoryPath(string ehrId) => EhrPath(ehrId) + "/directory";

    private static string VersionedCompositionPath(string ehrId, string versionedObjectUid)
        => EhrPath(ehrId) + "/versioned_composition/" + Segment(versionedObjectUid, nameof(versionedObjectUid));

    // An escaped single path segment; dot segments and unpaired surrogates are refused (see PathSegment).
    private static string Segment(string value, string paramName) => PathSegment.Escape(value, paramName);

    // The server reads a UUID in one spelling only (8-4-4-4-12 ASCII hex digits), so anything else, a version uid included, is
    // refused here with fixed text. Hex digits and hyphens need no escaping.
    private static string CanonicalUuid(string value, string paramName, string subject)
    {
        ArgumentNullException.ThrowIfNull(value, paramName);
        if (value.Length != 36 || !CanonicalUuidLayout(value))
        {
            throw new ArgumentException($"The {subject} must be a UUID in its canonical hyphenated form.", paramName);
        }

        return value;
    }

    private static string PurgeEhrSegment(string ehrId) => CanonicalUuid(ehrId, nameof(ehrId), "EHR id");

    private static bool CanonicalUuidLayout(string value)
    {
        for (int index = 0; index < value.Length; index++)
        {
            if (index is 8 or 13 or 18 or 23 ? value[index] != '-' : !char.IsAsciiHexDigit(value[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static string VersionAtTime(DateTimeOffset? versionAtTime)
        => versionAtTime is { } time ? "?version_at_time=" + VersionAtTimeValue(time) : string.Empty;

    private static string VersionAtTimeValue(DateTimeOffset time)
        => Uri.EscapeDataString(time.ToString(VersionAtTimeFormat, CultureInfo.InvariantCulture));

    // The directory's two optional filters. The path is the server's to interpret, so it is sent verbatim as one escaped value;
    // an empty one is left out like a null one (both select the root), and an unpaired surrogate, which escaping would send
    // as U+FFFD, a different path, is refused first.
    private static string DirectoryQuery(DateTimeOffset? versionAtTime, string? path)
    {
        List<string> parts = [];
        if (versionAtTime is { } time)
        {
            parts.Add("version_at_time=" + VersionAtTimeValue(time));
        }

        if (!string.IsNullOrEmpty(path))
        {
            parts.Add("path=" + Uri.EscapeDataString(Utf8Text.RequireValid(path, nameof(path))));
        }

        return parts.Count == 0 ? string.Empty : "?" + string.Join('&', parts);
    }

    private static void IfMatch(HttpRequestMessage request, string precedingVersionUid)
    {
        ArgumentNullException.ThrowIfNull(precedingVersionUid);
        if (!ObjectVersionId.TryParse(precedingVersionUid, out _) || !HeaderText.IsVisible(precedingVersionUid) || precedingVersionUid.AsSpan().IndexOfAny('"', '\\') >= 0)
        {
            throw new ArgumentException("The preceding version uid must be an OBJECT_VERSION_ID of visible ASCII without quotes or backslashes.", nameof(precedingVersionUid));
        }

        request.Headers.TryAddWithoutValidation("If-Match", "\"" + precedingVersionUid + "\"");
    }

    private static void Commit(HttpRequestMessage request, OpenEhrCommitMetadata? commit)
    {
        if (commit?.VersionHeader is { } version)
        {
            request.Headers.TryAddWithoutValidation("openehr-version", version);
        }

        if (commit?.AuditHeader is { } audit)
        {
            request.Headers.TryAddWithoutValidation("openehr-audit-details", audit);
        }
    }

    private static ByteArrayContent JsonContent(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            write(writer);
        }

        return Content(buffer.WrittenSpan.ToArray(), Json);
    }

    private static ByteArrayContent Content(byte[] bytes, string mediaType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return content;
    }

    // Checked before anything is sent; the parser's message is not kept because it quotes the template. The bytes are UTF-8
    // whatever the XML declaration says, so the charset must say so: the server prefers it to the declaration, and without
    // it a template declaring ISO-8859-1 would be decoded as Latin-1 and stored garbled.
    private static ByteArrayContent TemplateContent(string templateXml)
    {
        ArgumentNullException.ThrowIfNull(templateXml);
        if (!XmlText.IsWellFormedDocument(templateXml))
        {
            throw new ArgumentException("The template is not a well-formed XML document without a DTD.", nameof(templateXml));
        }

        ByteArrayContent content = Content(Encoding.UTF8.GetBytes(templateXml), Xml);
        content.Headers.ContentType!.CharSet = "utf-8";
        return content;
    }

    // Template uploads answer with nothing, {"template_id": "..."} or the stored template as XML.
    private static OpenEhrWriteResponse<string> ReadTemplateWrite(OpenEhrResponse metadata, byte[] body, MediaTypeHeaderValue? contentType)
    {
        if (body.Length == 0)
        {
            return new OpenEhrWriteResponse<string>(metadata, null, null);
        }

        return ResponseBody.TryReadIdentifier(body, contentType, "template_id") is { } identifier
            ? new OpenEhrWriteResponse<string>(metadata, null, identifier)
            : new OpenEhrWriteResponse<string>(metadata, XmlText.Read(body, contentType), null);
    }

    private ByteArrayContent RmContent(object rm) => _options.Format == OpenEhrContentFormat.Xml
        ? Content(OpenEhrXml.SerializeToUtf8Bytes(rm, _options.XmlNamespace), Xml)
        : Content(OpenEhrJson.SerializeToUtf8Bytes(rm), Json);

    // RM writes answer with nothing (minimal), {"uid": "..."} (identifier) or the stored object (representation).
    private OpenEhrWriteResponse<T> ReadRmWrite<T>(OpenEhrResponse metadata, byte[] body, MediaTypeHeaderValue? contentType)
        where T : class
    {
        if (body.Length == 0)
        {
            return new OpenEhrWriteResponse<T>(metadata, null, null);
        }

        return ResponseBody.TryReadIdentifier(body, contentType, "uid") is { } identifier
            ? new OpenEhrWriteResponse<T>(metadata, null, identifier)
            : new OpenEhrWriteResponse<T>(metadata, ReadRm<T>(body, contentType), null);
    }

    // The body limit doubles as the XML reader's budget, so XML is bounded exactly as JSON is.
    private T ReadRm<T>(byte[] body, MediaTypeHeaderValue? contentType)
        where T : class
        => ResponseBody.ReadRm<T>(body, contentType, _httpClient.MaxResponseContentBufferSize);

    // RM reads and representation writes prefer the configured format. Identifier and minimal answers are JSON or empty.
    private string RmAccept() => _options.Format == OpenEhrContentFormat.Xml ? XmlPreferred : Json;

    private string RmWriteAccept(OpenEhrReturn returnPreference) => returnPreference == OpenEhrReturn.Representation ? RmAccept() : Json;

    private Task<OpenEhrWriteResponse<Ehr>> CreateEhrAsync(HttpMethod method, string path, EhrStatus? ehrStatus, OpenEhrReturn returnPreference, CancellationToken cancellationToken)
    {
        HttpRequestMessage request = WriteRequest(method, path, returnPreference, RmWriteAccept(returnPreference));
        if (ehrStatus is not null)
        {
            request.Content = RmContent(ehrStatus);
        }

        return SendAsync(request, Created, ReadRmWrite<Ehr>, cancellationToken);
    }

    private Task<OpenEhrResponse<T>> GetRmAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
        => SendAsync(
            Request(HttpMethod.Get, path, RmAccept()),
            Ok,
            (metadata, body, contentType) => new OpenEhrResponse<T>(metadata, ReadRm<T>(body, contentType)),
            cancellationToken);

    // A REST API shape that exists only as JSON.
    private Task<OpenEhrResponse<T>> ReadAsync<T>(HttpRequestMessage request, HttpStatusCode[] expected, Func<byte[], T> parse, CancellationToken cancellationToken)
        => SendAsync(request, expected, (metadata, body, contentType) => new OpenEhrResponse<T>(metadata, ResponseBody.ReadJson(body, contentType, parse)), cancellationToken);

    private HttpRequestMessage Request(HttpMethod method, string relativePathAndQuery, string accept)
        => Request(method, _address.BaseUri, relativePathAndQuery, accept);

    // The tenant-admin routes sit beside the openEHR base, so they have their own.
    private HttpRequestMessage TemplateAdminRequest(HttpMethod method, string escapedTemplateId)
        => Request(
            method,
            _address.TemplateAdminBaseUri ?? throw new InvalidOperationException("Template replace and delete are tenant-qualified admin operations: create the address with OpenEhrServiceAddress.ForTenant."),
            escapedTemplateId,
            Json);

    // The physical delete routes sit beside the openEHR base too. The reason is always sent, so the request never depends on
    // the server's default, and an undefined value is refused here rather than sent as a number the server would answer 400.
    private HttpRequestMessage AdminEhrRequest(string escapedPath, OpenEhrPurgeReason reason)
    {
        string name = reason switch
        {
            OpenEhrPurgeReason.GdprErasure => nameof(OpenEhrPurgeReason.GdprErasure),
            OpenEhrPurgeReason.AdministrativeCorrection => nameof(OpenEhrPurgeReason.AdministrativeCorrection),
            _ => throw new ArgumentOutOfRangeException(nameof(reason)),
        };
        return Request(
            HttpMethod.Delete,
            _address.AdminEhrBaseUri ?? throw new InvalidOperationException("Purging is a tenant-qualified admin operation: create the address with OpenEhrServiceAddress.ForTenant."),
            escapedPath + "?reason=" + name,
            Json);
    }

    private static HttpRequestMessage Request(HttpMethod method, Uri baseUri, string relativePathAndQuery, string accept)
    {
        // The base URI is absolute and ends in '/', and every relative part is escaped, so concatenation is exact;
        // HttpClient.BaseAddress is never consulted. Accept is one of this class's constants, sent exactly as written.
        var request = new HttpRequestMessage(method, new Uri(baseUri.AbsoluteUri + relativePathAndQuery));
        request.Headers.TryAddWithoutValidation("Accept", accept);
        return request;
    }

    private HttpRequestMessage WriteRequest(HttpMethod method, string relativePath, OpenEhrReturn returnPreference, string accept)
    {
        string prefer = returnPreference switch
        {
            OpenEhrReturn.Minimal => "return=minimal",
            OpenEhrReturn.Representation => "return=representation",
            OpenEhrReturn.Identifier => "return=identifier",
            _ => throw new ArgumentOutOfRangeException(nameof(returnPreference)),
        };
        HttpRequestMessage request = Request(method, relativePath, accept);
        request.Headers.TryAddWithoutValidation("Prefer", prefer);
        return request;
    }

    private async Task<TResult> SendAsync<TResult>(
        HttpRequestMessage request,
        HttpStatusCode[] expected,
        Func<OpenEhrResponse, byte[], MediaTypeHeaderValue?, TResult> complete,
        CancellationToken cancellationToken,
        bool locationOnOk = false)
    {
        using (request)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await AuthorizeAsync(request, cancellationToken).ConfigureAwait(false);

            // HttpClient.Timeout covers only the headers under ResponseHeadersRead, so the same deadline, counted from the
            // send, is applied to the body and reported the way HttpClient reports it.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_httpClient.Timeout);

            using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            byte[]? body;
            try
            {
                body = await ReadBodyAsync(response.Content, _httpClient.MaxResponseContentBufferSize, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string timedOut = string.Create(CultureInfo.InvariantCulture, $"The request was canceled due to the configured HttpClient.Timeout of {_httpClient.Timeout.TotalSeconds} seconds elapsing.");
                throw new TaskCanceledException(timedOut, new TimeoutException(timedOut));
            }

            // A body too large to read still has one.
            var metadata = new OpenEhrResponse(response, request.RequestUri!, hasBody: body is not { Length: 0 }, locationOnOk);
            if (body is null)
            {
                throw OpenEhrApiException.BodyTooLarge(request.Method, metadata);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw OpenEhrApiException.Rejected(request.Method, metadata, body);
            }

            if (!expected.Contains(response.StatusCode))
            {
                throw OpenEhrApiException.UnexpectedStatus(request.Method, metadata);
            }

            try
            {
                return complete(metadata, body, response.Content.Headers.ContentType);
            }
            catch (Exception exception) when (exception is JsonException or XmlException)
            {
                // The parse failure is dropped on purpose: its message quotes server-controlled names and values.
                throw OpenEhrApiException.UnreadableBody(request.Method, metadata);
            }
        }
    }

    // The body, or null when it is longer than limit. Status and headers are already in hand (ResponseHeadersRead), and at
    // most limit + 1 bytes are read, so a body of unknown length cannot exhaust memory. HttpClient enforces the same limit
    // only when it buffers, and then without the status.
    private static async Task<byte[]?> ReadBodyAsync(HttpContent content, long limit, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > limit)
        {
            return null;
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = new ArrayBufferWriter<byte>();
            while (true)
            {
                int wanted = (int)Math.Min(16 * 1024, limit + 1 - buffer.WrittenCount);
                int read;
                try
                {
                    read = await stream.ReadAsync(buffer.GetMemory(wanted)[..wanted], cancellationToken).ConfigureAwait(false);
                }
                catch (IOException exception) when (!cancellationToken.IsCancellationRequested)
                {
                    // A body that fails mid-read is a transport failure, reported as HttpClient reports it when it buffers.
                    // Cancellation and timeout keep their own paths.
                    HttpRequestError error = exception is HttpIOException http ? http.HttpRequestError : HttpRequestError.Unknown;
                    throw new HttpRequestException(error, "The response body could not be read.", exception);
                }

                if (read == 0)
                {
                    return buffer.WrittenSpan.ToArray();
                }

                buffer.Advance(read);
                if (buffer.WrittenCount > limit)
                {
                    return null;
                }
            }
        }
    }

    private async ValueTask AuthorizeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (accessTokenProvider is null)
        {
            return;
        }

        string? token = await accessTokenProvider(cancellationToken).ConfigureAwait(false);
        if (token is null)
        {
            return;
        }

        // The initial request URI decides; redirects and the transport below are the HttpClient's.
        if (request.RequestUri!.Scheme != Uri.UriSchemeHttps && !allowInsecureCredentialTransport)
        {
            throw new InvalidOperationException(
                "The access token was not sent because the request is not HTTPS. Use an https server root, or allow insecure credential transport for development only.");
        }

        if (!HeaderText.IsVisible(token))
        {
            throw new InvalidOperationException("The access token provider returned a value that is not a valid bearer token.");
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }
}
