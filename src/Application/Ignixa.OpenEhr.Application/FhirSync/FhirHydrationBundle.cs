// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.Specification.Generated;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Builds the collection Bundle the FHIR sync job converts for a history entry whose subject is a Patient of the
/// tenant's source: <c>{"resourceType":"Bundle","type":"collection","entry":[{"fullUrl":…,"resource":&lt;the entry's
/// resource&gt;},{"fullUrl":…,"resource":&lt;the Patient&gt;}]}</c>, each <c>fullUrl</c> the resource's URL on the source
/// (so the engine resolves the subject reference to the Patient entry, on the tenant's source). Thread-safe.
/// </summary>
/// <remarks>
/// The resources are copied as raw UTF-8 JSON, never re-serialised, so the engine reads them as the source wrote them
/// and measures the Bundle through its own raw ingress bounds. The entry's resource is a JSON value the walker already
/// parsed; bytes that are not one JSON value are refused (<see cref="Refusal.UnreadableEntry"/>), never thrown for. The
/// Patient read is parsed here (depth 64, its size already bounded by the client) only to check its identity: a single
/// JSON object whose <c>resourceType</c> is <c>Patient</c> and whose <c>id</c> is the one requested, and whose
/// <c>meta.versionId</c>, when it supplies one, is a FHIR id (and the one requested, for a versioned read), each read
/// strictly (once, decodable, among decodable member names), so a source cannot hand the engine some other resource or
/// version as the Patient, nor one whose identity the engine would read otherwise or drop, nor splice anything into the
/// Bundle around it.
/// </remarks>
internal static class FhirHydrationBundle
{
    private const string PatientType = "Patient";
    private const string History = "/_history";

    private static readonly JsonDocumentOptions PatientJsonOptions = new() { MaxDepth = 64 };

    // The R4 definitions the engine reads a source's elements by (FhirConnect's R4Schema, which is internal, wraps this
    // provider; its definitions are static and read-only, so one instance is safe across threads).
    private static readonly R4CoreSchemaProvider Schema = new();

    // The characters a reference's written REST base may hold: a superset of the engine's subject grammar (FhirConnect's
    // SubjectLiteral.RestBase, src/Core/Ignixa.OpenEhr.FhirConnect/Reading/SubjectLiteral.cs:17) with upper-case letters,
    // which System.Uri folds in a scheme or host. Anything else ('%', '\', white space, '?', '#', ';', non-ASCII) System.Uri
    // could decode, rewrite or trim into the source's base, so it names no version.
    private static readonly SearchValues<char> BaseCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~!$&'()*+,=:@/[]");

    /// <summary>Why <see cref="TryCreate"/> built no Bundle.</summary>
    public enum Refusal
    {
        /// <summary>The Patient read is not the Patient (or the version) requested, or its identity cannot be read for certain.</summary>
        NotThePatient,

        /// <summary>The entry's resource bytes are not one JSON value, so they cannot be copied into the Bundle.</summary>
        UnreadableEntry,
    }

    private enum Member
    {
        Absent,
        Found,
        Malformed,
    }

    /// <summary>
    /// Returns the version of the Patient <paramref name="patientId"/> to read for <paramref name="entry"/>'s resource,
    /// or null to read its current version (the sync job's read policy when no single version is named). The engine
    /// names the subject without a version (<c>FhirSubjectIdentity</c>) but resolves a versioned reference only to the
    /// version it names, so a version is read when every reference to that Patient in the resource's own top-level
    /// subject elements names the same one. Null when one of them names no version, when two name different versions
    /// (no single read satisfies both: the engine then reports what it cannot resolve), when none names the Patient, or
    /// when a subject element cannot be read for certain (a member name that cannot be decoded, a duplicate member).
    /// Never throws for the resource's content.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The subject elements are those the engine maps for the resource's type (FhirConnect's <c>FhirSource.CheckSubjects</c>,
    /// src/Core/Ignixa.OpenEhr.FhirConnect/Reading/FhirSource.Subjects.cs:52-106, internal, so mirrored here): its R4
    /// elements named <c>subject</c> and <c>patient</c> that allow a Reference, read at their JSON key
    /// (<c>subjectReference</c> for a choice), every repetition of a repeating one and the one object of a single one. So
    /// a member the resource's type does not have (<c>Observation.patient</c>) is not read: the engine ignores it.
    /// </para>
    /// <para>
    /// Only the entry's resource itself is read, never a resource it holds (<c>contained</c>, <c>Bundle.entry.resource</c>,
    /// <c>Parameters.parameter.resource</c>): which of those the engine admits is its own decision (it drops, for example, a
    /// <c>Parameters</c> group with a <c>null</c> item), so a nested reference does not affect the version read. When a
    /// nested reference names another version than the one read, the engine reports what it cannot resolve.
    /// </para>
    /// <para>
    /// A reference names the Patient when its literal is <c>Patient/{patientId}</c> (relative, so on the source the
    /// resource's <c>fullUrl</c> places it) or <c>{base}Patient/{patientId}</c> with a written base that is the source's
    /// when compared canonically (<see cref="FhirIntegrationTenant.RestBase"/>, the form the configured base is validated
    /// in and the engine reports a base in: case-insensitive scheme and host, no default port), each optionally followed
    /// by <c>/_history/{vid}</c> with <c>vid</c> a FHIR id other than a dot segment. A base with a dot segment
    /// (<c>/./</c>, <c>/../</c>, which the engine refuses and System.Uri would resolve) or any character outside the
    /// engine's grammar names no Patient. This is the job's comparison, not the engine's written-reference rules: the
    /// engine establishes a subject from a lower-case scheme and host only, so for a reference it does not establish a
    /// Patient from (<c>HTTPS://FHIR.EXAMPLE.ORG/…</c>) nothing is read, whatever version this returns. The version only
    /// selects what is read: the request is built from the configured <c>SourceBaseUrl</c>, the Patient's validated id and
    /// this validated version, never from the reference's text.
    /// </para>
    /// </remarks>
    public static string? SubjectVersion(string sourceBaseUrl, FhirHistoryEntry entry, string patientId)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(entry.Resource, PatientJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            var references = new SubjectReferences(FhirIntegrationTenant.RestBase(sourceBaseUrl), patientId);
            references.ReadResource(document.RootElement);
            return references.Version;
        }
    }

    /// <summary>
    /// Builds the Bundle of <paramref name="entry"/>'s resource and the Patient <paramref name="patientId"/> read as
    /// <paramref name="patientBody"/>. False with <see cref="Refusal.NotThePatient"/> when the body is not that Patient:
    /// not JSON within the bounds, not an object, another resource type or id, a <c>meta</c> or <c>meta.versionId</c>
    /// that cannot be read for certain or is not a FHIR id, or, when <paramref name="patientVersion"/> is given, another
    /// <c>meta.versionId</c> or none. Each identity field (<c>resourceType</c>, <c>id</c>, <c>meta</c> and its
    /// <c>versionId</c>) that is present must occur once, as a string that can be decoded (<c>meta</c> an object), in an
    /// object whose member names can all be decoded (never the last of two, never an exception). A latest read
    /// (<paramref name="patientVersion"/> null) requires no version, but reads one it supplies as strictly. False with
    /// <see cref="Refusal.UnreadableEntry"/> when the entry's resource bytes are not one JSON value. Never throws for
    /// either's content. <paramref name="patientValue"/> is the Patient's JSON value exactly as the Bundle embeds it,
    /// without the whitespace around it in <paramref name="patientBody"/>: what a caller that converts the Patient
    /// alone must use, since the engine bounds its input including formatting.
    /// </summary>
    public static bool TryCreate(
        string sourceBaseUrl,
        FhirHistoryEntry entry,
        string patientId,
        string? patientVersion,
        ReadOnlyMemory<byte> patientBody,
        [NotNullWhen(true)] out byte[]? bundle,
        [NotNullWhen(true)] out byte[]? patientValue,
        out Refusal refusal)
    {
        bundle = null;
        patientValue = null;
        refusal = Refusal.NotThePatient;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(patientBody, PatientJsonOptions);
        }
        catch (JsonException)
        {
            return false;
        }

        using (document)
        {
            JsonElement patient = document.RootElement;
            if (patient.ValueKind != JsonValueKind.Object
                || IdentityString(patient, "resourceType") != PatientType
                || IdentityString(patient, "id") != patientId
                || !TryReadVersion(patient, out string? version)
                || (patientVersion is not null && version != patientVersion))
            {
                return false;
            }

            var buffer = new ArrayBufferWriter<byte>(entry.Resource.Length + patientBody.Length + 512);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("resourceType", "Bundle");
                writer.WriteString("type", "collection");
                writer.WriteStartArray("entry");
                try
                {
                    WriteEntry(writer, $"{sourceBaseUrl}/{entry.ResourceType}/{entry.LogicalId}", entry.Resource.Span);
                }
                catch (Exception exception) when (exception is JsonException or ArgumentException)
                {
                    // WriteRawValue validates the bytes as one JSON value (Utf8JsonReader's defaults): JsonException for
                    // malformed JSON, ArgumentException for none. The writer is abandoned with the buffer.
                    refusal = Refusal.UnreadableEntry;
                    return false;
                }

                // The raw value is a view into the document, which is disposed below: copied once, embedded and returned.
                patientValue = JsonMarshal.GetRawUtf8Value(patient).ToArray();
                WriteEntry(writer, $"{sourceBaseUrl}/{PatientType}/{patientId}", patientValue);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            bundle = buffer.WrittenSpan.ToArray();
            return true;
        }
    }

    private static void WriteEntry(Utf8JsonWriter writer, string fullUrl, ReadOnlySpan<byte> resource)
    {
        writer.WriteStartObject();
        writer.WriteString("fullUrl", fullUrl);
        writer.WritePropertyName("resource");
        writer.WriteRawValue(resource);
        writer.WriteEndObject();
    }

    // An identity field's value: the one member `name` of `element` as a decoded string, else null (absent, twice, not a
    // string, not decodable, or beside a member whose name cannot be decoded, which may be anything).
    private static string? IdentityString(JsonElement element, string name) =>
        Find(element, name, out JsonElement value) == Member.Found && value.ValueKind == JsonValueKind.String ? Decode(value) : null;

    // Whether the Patient's version can be read for certain, and the version (null when it supplies none): `meta`, when
    // present, once and an object; its `versionId`, when present, once, a decodable string and a FHIR id. A latest read
    // accepts no version; a versioned read then fails the comparison.
    private static bool TryReadVersion(JsonElement resource, out string? version)
    {
        version = null;
        switch (Find(resource, "meta", out JsonElement meta))
        {
            case Member.Absent:
                return true;
            case Member.Malformed:
                return false;
        }

        if (meta.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        switch (Find(meta, "versionId", out JsonElement versionId))
        {
            case Member.Absent:
                return true;
            case Member.Malformed:
                return false;
        }

        version = versionId.ValueKind == JsonValueKind.String ? Decode(versionId) : null;
        return version is not null && FhirSourceVersion.IsId(version);
    }

    // The member `name` of the object `element` by enumerating its members, since JsonElement.TryGetProperty returns the
    // last of duplicate members and throws for a name it cannot decode: Malformed when a member's name cannot be decoded
    // or `name` occurs more than once.
    private static Member Find(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        var found = Member.Absent;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (Name(property) is not { } propertyName)
            {
                return Member.Malformed;
            }

            if (propertyName == name)
            {
                if (found == Member.Found)
                {
                    return Member.Malformed;
                }

                found = Member.Found;
                value = property.Value;
            }
        }

        return found;
    }

    // A member's name, or null when it cannot be decoded (an escaped unpaired surrogate, as Decode).
    private static string? Name(JsonProperty property)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // A JSON string, or null when it cannot be decoded: JSON's grammar allows an escaped unpaired surrogate ("\ud800"),
    // which a .NET string cannot hold, and GetString throws for it (its only failure on a string). Such a read is not the
    // Patient (null), like any other; the exception's text is not kept.
    private static string? Decode(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // The references to one Patient in a resource's own top-level subject elements (never a resource it holds), and the
    // one version they all name (SubjectVersion).
    private sealed class SubjectReferences(string sourceRestBase, string patientId)
    {
        private readonly string _relative = $"{PatientType}/{patientId}";
        private string? _version;
        private bool _current;

        // The version every reference names; null when none names the Patient, or the current version must be read.
        public string? Version => _current ? null : _version;

        public void ReadResource(JsonElement resource)
        {
            // R4Schema.IsConcreteResource (R4Schema.cs:33): the type's exact name, a resource, not abstract.
            if (resource.ValueKind != JsonValueKind.Object
                || IdentityString(resource, "resourceType") is not { } type
                || Schema.GetTypeDefinition(type) is not { Info: { IsResource: true, IsAbstract: false } info } definition
                || info.Name != type)
            {
                // Not a resource the engine reads: it refuses the source (or the resource), so nothing is hydrated from
                // it; the current version is the safe read.
                _current = true;
                return;
            }

            ReadSubjects(resource, definition);
        }

        // FhirSource.CheckSubjects (FhirSource.Subjects.cs:54-85): the elements subject and patient of the resource's
        // type that allow a Reference, at their JSON key; a repeating one's array items, a single one's object.
        private void ReadSubjects(JsonElement resource, IType definition)
        {
            foreach (string name in (string[])["subject", "patient"])
            {
                if (Child(definition, name) is not { } element
                    || element is not ITypeExtended { Types: var types }
                    || !types.Any(type => type.Code == "Reference"))
                {
                    continue;
                }

                string key = element.Info.IsChoiceElement ? name + "Reference" : name;
                switch (Find(resource, key, out JsonElement member))
                {
                    case Member.Absent:
                        continue;
                    case Member.Malformed:
                        _current = true;
                        return;
                }

                IEnumerable<JsonElement> references = element.IsCollection
                    ? member.ValueKind == JsonValueKind.Array ? member.EnumerateArray() : []
                    : [member];
                foreach (JsonElement reference in references.Where(reference => reference.ValueKind == JsonValueKind.Object))
                {
                    ReadReference(reference);
                }
            }
        }

        private void ReadReference(JsonElement reference)
        {
            switch (Find(reference, "reference", out JsonElement literal))
            {
                case Member.Absent:
                    return; // Known by an identifier alone: it names no version.
                case Member.Malformed:
                    _current = true;
                    return;
            }

            if (literal.ValueKind != JsonValueKind.String)
            {
                return;
            }

            if (Decode(literal) is not { } text)
            {
                _current = true;
                return;
            }

            if (!NamesPatient(text, out string? version))
            {
                return;
            }

            if (version is null || (_version is not null && _version != version))
            {
                _current = true;
                return;
            }

            _version = version;
        }

        // Whether `text` names the Patient on the source (relative, or under a written base that is the source's
        // canonically), and the version it names, if any.
        private bool NamesPatient(string text, out string? version)
        {
            version = null;
            string target = text;
            int slash = text.LastIndexOf('/', StringComparison.Ordinal);
            if (slash > 0 && text.AsSpan(0, slash).EndsWith(History, StringComparison.Ordinal))
            {
                version = text[(slash + 1)..];
                target = text[..(slash - History.Length)];
                if (version is "." or ".." || !FhirSourceVersion.IsId(version))
                {
                    version = null;
                    return false;
                }
            }

            if (target == _relative)
            {
                return true;
            }

            if (!target.EndsWith("/" + _relative, StringComparison.Ordinal) || !IsSourceBase(target[..^_relative.Length]))
            {
                version = null;
                return false;
            }

            return true;
        }

        // Whether a reference's written base (ending in '/') is the source's: compared in the canonical form the job's
        // configured base and the engine's reported bases are both in (FhirIntegrationTenant.RestBase).
        private bool IsSourceBase(string written) =>
            !written.AsSpan().ContainsAnyExcept(BaseCharacters)
            && !written.Contains("/./", StringComparison.Ordinal)
            && !written.Contains("/../", StringComparison.Ordinal)
            && Uri.TryCreate(written, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.UserInfo.Length == 0
            && string.Equals(FhirIntegrationTenant.RestBase(written), sourceRestBase, StringComparison.Ordinal);

        // R4Schema.Element (src/Core/Ignixa.OpenEhr.FhirConnect/Writing/R4Schema.cs:44): the child named `name`.
        private static IType? Child(IType definition, string name) =>
            definition.Children.FirstOrDefault(child => child.Info.Name == name);
    }
}
