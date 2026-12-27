// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// A <c>POST /ehr/{ehr_id}/contribution</c> body read into what <see cref="CommitContributionCommand"/> takes (ITS-REST
/// 1.1.0, specifications-ITS-REST commit <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>ehr-validation.openapi.yaml</c>,
/// schema <c>NewContribution</c>). Only <see cref="Parse"/> and <see cref="ParseXml"/> create one.
/// </summary>
/// <remarks>
/// <para>
/// The envelope is not an RM type (its <c>versions</c> are UPDATE_VERSIONs, the RM's are OBJECT_REFs), so it is read
/// here, as strictly as <see cref="OpenEhrJson"/> reads RM objects: a JSON object with only the spec's attributes, each
/// once (<c>null</c> is absent), and every RM value in it read by <see cref="OpenEhrJson"/> at its slot's static type:
/// <c>uid</c> a HIER_OBJECT_ID whose value is a bare UUID; <c>versions</c> (required) of <c>preceding_version_uid</c>
/// (OBJECT_VERSION_ID), <c>lifecycle_state</c> (DV_CODED_TEXT), <c>data</c> (a LOCATABLE with its <c>_type</c>) and
/// <c>commit_audit</c>; <c>audit</c> (required). Both audits are UPDATE_AUDITs: <c>change_type</c>, <c>description</c>,
/// <c>committer</c>, an optional <c>system_id</c> and <c>time_committed</c>. A <c>_type</c> is optional and, when given,
/// must be <c>CONTRIBUTION</c>, <c>UPDATE_VERSION</c> or <c>ORIGINAL_VERSION</c>, and <c>UPDATE_AUDIT</c> or
/// <c>AUDIT_DETAILS</c>, as the spec asks servers to accept.
/// </para>
/// <para>
/// The server stamps every audit's <c>system_id</c> and <c>time_committed</c> (see <see cref="AuditInput"/>): a given
/// <c>time_committed</c> must be a DV_DATE_TIME whose value is an openEHR ISO 8601 date-time
/// (<see cref="Iso8601DateTime"/>) and is then ignored; a given <c>system_id</c> must be a well-formed system id
/// by the rule configured system ids follow (<see cref="ConfiguredSystemIdProvider"/>: a HIER_OBJECT_ID root with no
/// <c>::</c> extension) and is then ignored, so another system's id is accepted (F44). A version's <c>signature</c> and
/// non-empty <c>attestations</c> are refused: the server does not keep them, and dropping them would be silent. A
/// version whose <c>_type</c> is <c>ORIGINAL_VERSION</c> may also carry that type's <c>uid</c> and <c>contribution</c>
/// (elsewhere they are unknown attributes); they must be a well-formed OBJECT_VERSION_ID and OBJECT_REF
/// (canonical JSON that <see cref="RmValidator.Validate"/> accepts) and are then ignored: the server assigns both (CNF
/// fixtures send them), so nothing is lost. <c>other_input_version_uids</c> is not accepted.
/// </para>
/// <para>
/// The first problem found, in document order of the spec's attributes, is the answer, once the number of versions is
/// within the server's bound (see <see cref="Parse"/>): <see cref="OpenEhrProblem.Invalid"/>
/// with one fixed message that names the attribute (a JSON location, as <see cref="OpenEhrJsonContent"/> reports it, or
/// for a name that does not decode its object) and never a value. A name or string that is not valid UTF-8 or escapes a
/// lone surrogate is not canonical JSON. Whether the versions and audits make a valid commit (change types, lifecycle
/// states, content) is the Application's to judge.
/// </para>
/// <para>
/// The same envelope in canonical XML is read by <see cref="ParseXml"/>, with the same attributes, checks and messages.
/// </para>
/// </remarks>
internal sealed partial class ContributionRequest
{
    private const string RmTypeName = "CONTRIBUTION";

    // OpenEhrJson reads 256 levels below a version's data, the fourth level of the envelope.
    private const int MaxDepth = 256 + 4;

    private static readonly string[] ContributionTypes = ["CONTRIBUTION"];
    private static readonly string[] VersionTypes = ["UPDATE_VERSION", "ORIGINAL_VERSION"];
    private static readonly string[] AuditTypes = ["UPDATE_AUDIT", "AUDIT_DETAILS"];
    private static readonly string[] ContributionAttributes = ["uid", "versions", "audit"];
    private static readonly string[] VersionAttributes = ["preceding_version_uid", "lifecycle_state", "data", "commit_audit", "signature", "attestations"];

    // uid and contribution are ORIGINAL_VERSION attributes the server assigns: read for their form only, then dropped, so
    // a client value cannot reach the committed version or the response.
    private static readonly string[] OriginalVersionAttributes = [.. VersionAttributes, "uid", "contribution"];
    private static readonly string[] AuditAttributes = ["system_id", "time_committed", "change_type", "description", "committer"];

    private ContributionRequest(Guid? uid, IReadOnlyList<ContributionVersionInput> versions, AuditInput audit)
    {
        Uid = uid;
        Versions = versions;
        Audit = audit;
    }

    /// <summary>Gets the contribution uid the client gave, or null for the server to mint one.</summary>
    public Guid? Uid { get; }

    /// <summary>Gets the versions, in request order.</summary>
    public IReadOnlyList<ContributionVersionInput> Versions { get; }

    /// <summary>Gets the contribution's own audit.</summary>
    public AuditInput Audit { get; }

    /// <summary>Reads <paramref name="body"/> (see the remarks), refusing more than <paramref name="maxVersions"/> versions.</summary>
    /// <remarks>
    /// The bound is a resource bound, checked before the envelope is read at all, like the body size: the reader counts
    /// each <c>versions</c> array of the root object and stops at the first item past the bound, so an oversized array is
    /// never parsed into a document nor into versions, and is <see cref="OpenEhrProblem.Invalid"/>
    /// (<c>versions has more than N items.</c>, N the server's bound) whatever else the body holds.
    /// </remarks>
    public static OpenEhrResult<ContributionRequest> Parse(ReadOnlyMemory<byte> body, int maxVersions)
        => ParseEnvelope<ContributionRequest>(body, maxVersions, static (reader, root) => reader.Contribution<Locatable, ContributionVersionInput, ContributionRequest>(
            root, reader.Rm<Locatable>, static (data, preceding, audit) => new ContributionVersionInput(data, preceding, audit),
            static (uid, versions, audit) => new ContributionRequest(uid, versions, audit)));

    public static OpenEhrResult<Simplified> ParseSdt(
        ReadOnlyMemory<byte> body, int maxVersions, string templateId, SdtShape shape) =>
        ParseEnvelope<Simplified>(body, maxVersions, (reader, root) => reader.Contribution<SdtBody, SdtContributionVersion, Simplified>(
            root, (data, _) => new SdtBody(templateId, shape, JsonMarshal.GetRawUtf8Value(data).ToArray()),
            static (data, preceding, audit) => new SdtContributionVersion(data, preceding, audit),
            static (uid, versions, audit) => new Simplified(uid, versions, audit)));

    public sealed record Simplified(Guid? Uid, IReadOnlyList<SdtContributionVersion> Versions, AuditInput Audit);

    private static OpenEhrResult<T> ParseEnvelope<T>(
        ReadOnlyMemory<byte> body, int maxVersions, Func<Reader, JsonElement, T?> read)
        where T : class
    {
        if (HasMoreVersionsThan(body.Span, maxVersions))
        {
            return TooManyVersions(maxVersions);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = MaxDepth });
        }
        catch (JsonException)
        {
            return NotCanonical("$");
        }

        using (document)
        {
            var reader = new Reader();
            T? request = read(reader, document.RootElement);

            return reader.Problem is { } problem ? problem : request!;
        }
    }

    private static OpenEhrProblem.Invalid NotCanonical(string jsonPath) => OpenEhrJsonContent.NotCanonical(RmTypeName, jsonPath);

    private static OpenEhrProblem.Invalid Invalid(string error) => new([error]);

    // The envelope's own failures, one message each whichever representation the body is in. field is the attribute's
    // name in the envelope (versions[0], versions[0].commit_audit, audit); a value is never quoted.
    private static OpenEhrProblem.Invalid TooManyVersions(int maxVersions) =>
        Invalid(string.Create(CultureInfo.InvariantCulture, $"versions has more than {maxVersions} items."));

    private static OpenEhrProblem.Invalid NotAContributionUid() =>
        Invalid("uid is not a contribution uid (a HIER_OBJECT_ID whose value is a UUID).");

    private static OpenEhrProblem.Invalid AuditRequired() => Invalid("audit is required.");

    private static OpenEhrProblem.Invalid NotSupported(string field, string name) => Invalid($"{field}.{name} is not supported.");

    private static OpenEhrProblem.Invalid NotASystemId(string field) =>
        Invalid($"{field}.system_id is not a system id (a UID with no '::' extension).");

    private static OpenEhrProblem.Invalid NotADateTime(string field) => Invalid($"{field}.time_committed is not an ISO 8601 date-time.");

    private static OpenEhrProblem.Invalid NotWellFormed(string field, string name, string rmType) =>
        Invalid($"{field}.{name} is not a well-formed {rmType}.");

    // The rule ConfiguredSystemIdProvider applies to configured system ids, from the same public Rm check.
    private static bool IsSystemId(string text) => HierObjectId.TryParse(text, out HierObjectId? id) && id.Extension is null;

    // A server-assigned value the client may send is read for its form only: RmValidator must find it valid (mandatory
    // attributes, BASE lexical forms of its ids).
    private static bool IsWellFormed(object value) => RmValidator.Validate(value).Count == 0;

    // One pass of the reader over the root object's attributes, with the envelope's MaxDepth so that it reads as far as
    // the parse would. JSON the parse refuses ends the count (the parse then answers); a name that does not decode is not
    // versions (the parse answers that too). An escaped or repeated versions is counted like any other.
    private static bool HasMoreVersionsThan(ReadOnlySpan<byte> body, int maxVersions)
    {
        var reader = new Utf8JsonReader(body, new JsonReaderOptions { MaxDepth = MaxDepth });
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool versions = IsVersions(ref reader);
                reader.Read();
                if (versions && reader.TokenType == JsonTokenType.StartArray)
                {
                    int count = 0;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (++count > maxVersions)
                        {
                            return true;
                        }

                        reader.Skip();
                    }
                }
                else
                {
                    reader.Skip();
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON the envelope accepts: the parse refuses it.
        }

        return false;
    }

    private static bool IsVersions(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.ValueTextEquals("versions"u8);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    // Whether a version's (first) _type is ORIGINAL_VERSION, looked up ahead of its attributes since it decides which
    // attributes the version has wherever it stands. A name that does not decode is skipped and a _type that does not
    // decode is not ORIGINAL_VERSION; the attribute pass reports either.
    private static bool IsOriginalVersion(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            try
            {
                if (!property.NameEquals("_type"u8))
                {
                    continue;
                }
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            try
            {
                return property.Value.ValueKind == JsonValueKind.String && property.Value.ValueEquals("ORIGINAL_VERSION"u8);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        return false;
    }

    // Reads depth first and keeps the first problem; a method that meets one returns null, and its caller stops.
    private sealed class Reader
    {
        public OpenEhrProblem? Problem { get; private set; }

        public TRequest? Contribution<TData, TVersion, TRequest>(
            JsonElement root,
            Func<JsonElement, string, TData?> readData,
            Func<TData?, ObjectVersionId?, AuditInput, TVersion> createVersion,
            Func<Guid?, IReadOnlyList<TVersion>, AuditInput, TRequest> createRequest)
            where TData : class
            where TVersion : class
            where TRequest : class
        {
            if (Attributes(root, "$", ContributionTypes, ContributionAttributes) is not { } attributes)
            {
                return null;
            }

            Guid? uid = null;
            if (attributes.TryGetValue("uid", out JsonElement uidElement))
            {
                if (Rm<HierObjectId>(uidElement, "$.uid") is not { } hierObjectId)
                {
                    return null;
                }

                if (!EhrRouteParameters.TryParseUuid(hierObjectId.Value, out Guid parsed))
                {
                    Fail(NotAContributionUid());
                    return null;
                }

                uid = parsed;
            }

            if (!attributes.TryGetValue("versions", out JsonElement versionsElement))
            {
                Fail(Invalid("versions is required."));
                return null;
            }

            if (Versions(versionsElement, readData, createVersion) is not { } versions)
            {
                return null;
            }

            if (!attributes.TryGetValue("audit", out JsonElement auditElement))
            {
                Fail(AuditRequired());
                return null;
            }

            return Audit(auditElement, "$.audit", "audit") is { } audit ? createRequest(uid, versions, audit) : null;
        }

        private List<TVersion>? Versions<TData, TVersion>(
            JsonElement element, Func<JsonElement, string, TData?> readData, Func<TData?, ObjectVersionId?, AuditInput, TVersion> createVersion)
            where TData : class
            where TVersion : class
        {
            if (element.ValueKind != JsonValueKind.Array)
            {
                Fail(NotCanonical("$.versions"));
                return null;
            }

            List<TVersion> versions = new(element.GetArrayLength());
            foreach (JsonElement version in element.EnumerateArray())
            {
                if (Version(version, versions.Count, readData, createVersion) is not { } input)
                {
                    return null;
                }

                versions.Add(input);
            }

            return versions;
        }

        private TVersion? Version<TData, TVersion>(
            JsonElement element, int index, Func<JsonElement, string, TData?> readData, Func<TData?, ObjectVersionId?, AuditInput, TVersion> createVersion)
            where TData : class
            where TVersion : class
        {
            string path = string.Create(CultureInfo.InvariantCulture, $"$.versions[{index}]");
            string field = string.Create(CultureInfo.InvariantCulture, $"versions[{index}]");
            string[] names = IsOriginalVersion(element) ? OriginalVersionAttributes : VersionAttributes;
            if (Attributes(element, path, VersionTypes, names) is not { } attributes)
            {
                return null;
            }

            if (attributes.ContainsKey("signature"))
            {
                Fail(NotSupported(field, "signature"));
                return null;
            }

            if (attributes.TryGetValue("attestations", out JsonElement attestations))
            {
                if (attestations.ValueKind != JsonValueKind.Array)
                {
                    Fail(NotCanonical($"{path}.attestations"));
                    return null;
                }

                if (attestations.GetArrayLength() > 0)
                {
                    Fail(NotSupported(field, "attestations"));
                    return null;
                }
            }

            if (!ServerAssigned<ObjectVersionId>(attributes, "uid", path, field, "OBJECT_VERSION_ID")
                || !ServerAssigned<ObjectRef>(attributes, "contribution", path, field, "OBJECT_REF"))
            {
                return null;
            }

            ObjectVersionId? precedingVersionUid = null;
            DvCodedText? lifecycleState = null;
            if (!Optional(attributes, "preceding_version_uid", path, ref precedingVersionUid)
                || !Optional(attributes, "lifecycle_state", path, ref lifecycleState))
            {
                return null;
            }

            TData? data = null;
            if (attributes.TryGetValue("data", out JsonElement payload) && (data = readData(payload, $"{path}.data")) is null)
            {
                return null;
            }

            AuditInput audit = AuditInput.Empty;
            if (attributes.TryGetValue("commit_audit", out JsonElement commitAudit))
            {
                if (Audit(commitAudit, $"{path}.commit_audit", $"{field}.commit_audit") is not { } commitAuditInput)
                {
                    return null;
                }

                audit = commitAuditInput;
            }

            return createVersion(data, precedingVersionUid, audit with { LifecycleState = lifecycleState });
        }

        private AuditInput? Audit(JsonElement element, string path, string field)
        {
            if (Attributes(element, path, AuditTypes, AuditAttributes) is not { } attributes)
            {
                return null;
            }

            if (attributes.TryGetValue("system_id", out JsonElement systemId) && !SystemId(systemId, $"{path}.system_id", field))
            {
                return null;
            }

            // Read for its form only: the server stamps the commit time, but a value that is not a date-time is refused
            // rather than ignored.
            DvDateTime? timeCommitted = null;
            DvCodedText? changeType = null;
            DvText? description = null;
            PartyProxy? committer = null;
            if (!Optional(attributes, "time_committed", path, ref timeCommitted))
            {
                return null;
            }

            if (timeCommitted is not null && !timeCommitted.TryParseValue(out _))
            {
                Fail(NotADateTime(field));
                return null;
            }

            bool read = Optional(attributes, "change_type", path, ref changeType)
                && Optional(attributes, "description", path, ref description)
                && Optional(attributes, "committer", path, ref committer);

            return read ? new AuditInput(committer, description, changeType) : null;
        }

        // Whether a client system id is well-formed (IsSystemId); false (with the problem) when it is not or does not decode.
        private bool SystemId(JsonElement element, string path, string field)
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                if (Decode(element, static value => value.GetString()!, path) is not { } text)
                {
                    return false;
                }

                if (IsSystemId(text))
                {
                    return true;
                }
            }

            Fail(NotASystemId(field));
            return false;
        }

        // The object's attributes that are not null, by name; null when it is not an object, repeats or does not know an
        // attribute, or has a _type other than the accepted ones.
        private Dictionary<string, JsonElement>? Attributes(JsonElement element, string path, string[] types, string[] names)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                Fail(NotCanonical(path));
                return null;
            }

            Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal);
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (Decode(property, static p => p.Name, path) is not { } name)
                {
                    return null;
                }

                string reportedName = name.Length > OpenEhrJsonContent.MaxReportedPathLength
                    ? name[..OpenEhrJsonContent.MaxReportedPathLength]
                    : name;
                string propertyPath = $"{path}.{reportedName}";
                bool isType = name == "_type";
                if ((!isType && !names.Contains(name, StringComparer.Ordinal)) || !seen.Add(name))
                {
                    Fail(NotCanonical(propertyPath));
                    return null;
                }

                if (isType)
                {
                    if (!TypeAccepted(property.Value, propertyPath, types))
                    {
                        return null;
                    }
                }
                else if (property.Value.ValueKind != JsonValueKind.Null)
                {
                    attributes[name] = property.Value;
                }
            }

            return attributes;
        }

        // A _type is absent (null) or one of the accepted type names; false (with the problem) otherwise.
        private bool TypeAccepted(JsonElement value, string path, string[] types)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Null:
                    return true;
                case JsonValueKind.String:
                    if (Decode(value, static v => v.GetString()!, path) is not { } type)
                    {
                        return false;
                    }

                    if (types.Contains(type, StringComparer.Ordinal))
                    {
                        return true;
                    }

                    break;
            }

            Fail(NotCanonical(path));
            return false;
        }

        // System.Text.Json keeps names and strings as the body's bytes and decodes them only when asked, throwing
        // InvalidOperationException when they are not UTF-8 or escape a lone surrogate. Every name and string this reader
        // reads itself (RM values are OpenEhrJson's) is decoded here, so such a body is not canonical JSON, at path.
        private string? Decode<TSource>(TSource source, Func<TSource, string> decode, string path)
        {
            try
            {
                return decode(source);
            }
            catch (InvalidOperationException)
            {
                Fail(NotCanonical(path));
                return null;
            }
        }

        // Reads the attribute when present; false (with the problem) when it is not canonical JSON for a T.
        private bool Optional<T>(Dictionary<string, JsonElement> attributes, string name, string path, ref T? value)
            where T : class
        {
            if (!attributes.TryGetValue(name, out JsonElement element))
            {
                return true;
            }

            value = Rm<T>(element, $"{path}.{name}");

            return value is not null;
        }

        // Reads a value the server assigns itself for its form only, then drops it: when present it must be canonical JSON
        // for a T that is well-formed (IsWellFormed); false (with the problem) otherwise.
        private bool ServerAssigned<T>(Dictionary<string, JsonElement> attributes, string name, string path, string field, string rmType)
            where T : class
        {
            T? value = null;
            if (!Optional(attributes, name, path, ref value))
            {
                return false;
            }

            if (value is not null && !IsWellFormed(value))
            {
                Fail(NotWellFormed(field, name, rmType));
                return false;
            }

            return true;
        }

        internal T? Rm<T>(JsonElement element, string path)
            where T : class
        {
            try
            {
                return OpenEhrJson.Deserialize<T>(JsonMarshal.GetRawUtf8Value(element));
            }
            catch (OpenEhrJsonException exception)
            {
                // The serializer's path is from the value's own root ($), which is path here.
                Fail(NotCanonical(path + exception.JsonPath.TrimStart('$')));
                return null;
            }
        }

        private void Fail(OpenEhrProblem problem) => Problem ??= problem;
    }
}
