// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;

namespace Ignixa.OpenEhr.Client;

/// <summary>The status and openEHR metadata headers of a successful response.</summary>
public class OpenEhrResponse
{
    internal OpenEhrResponse(HttpResponseMessage response, Uri requestUri, bool hasBody, bool locationOnOk = false)
    {
        StatusCode = response.StatusCode;
        ETag = ReadETag(response.Headers);
        Location = (response.StatusCode == HttpStatusCode.Created || (locationOnOk && response.StatusCode == HttpStatusCode.OK)) && response.Headers.Location is { } location
            ? (location.IsAbsoluteUri ? location : new Uri(requestUri, location))
            : null;
        LastModified = response.Content.Headers.LastModified;
        PreferenceApplied = Raw(response.Headers, "Preference-Applied");
        OpenEhrUri = Raw(response.Headers, "openehr-uri");
        OpenEhrVersion = Raw(response.Headers, "openehr-version");
        OpenEhrAuditDetails = Raw(response.Headers, "openehr-audit-details") ?? Raw(response.Headers, "openEHR-AUDIT_DETAILS");
        MediaType = hasBody ? Normalize(response.Content.Headers.ContentType?.MediaType) : null;
        SdtWarnings = OpenEhrSdtWarnings.Parse(Raw(response.Headers, "OpenEhr-Sdt-Warnings"));
    }

    private protected OpenEhrResponse(OpenEhrResponse metadata)
    {
        StatusCode = metadata.StatusCode;
        ETag = metadata.ETag;
        Location = metadata.Location;
        LastModified = metadata.LastModified;
        PreferenceApplied = metadata.PreferenceApplied;
        OpenEhrUri = metadata.OpenEhrUri;
        OpenEhrVersion = metadata.OpenEhrVersion;
        OpenEhrAuditDetails = metadata.OpenEhrAuditDetails;
        MediaType = metadata.MediaType;
        SdtWarnings = metadata.SdtWarnings;
    }

    public HttpStatusCode StatusCode { get; }

    /// <summary>
    /// The entity tag without its weak prefix and quotes: for versioned resources, the version uid
    /// (<c>{object_id}::{creating_system_id}::{version_tree_id}</c>) to send as the next preceding version.
    /// </summary>
    public string? ETag { get; }

    /// <summary>
    /// The absolute URI of the created resource: set for 201 Created and for the stored-query PUT's 200 (see
    /// <see cref="OpenEhrClient.StoreQueryAsync"/>), the statuses where the specification defines it; null otherwise.
    /// </summary>
    public Uri? Location { get; }

    public DateTimeOffset? LastModified { get; }

    public string? PreferenceApplied { get; }

    /// <summary>The <c>openehr-uri</c> header (<c>ehr:/...</c>), matched case-insensitively.</summary>
    public string? OpenEhrUri { get; }

    /// <summary>
    /// The raw <c>openehr-version</c> header. Header names are case-insensitive, so this also reads the legacy
    /// spelling <c>openEHR-VERSION</c>.
    /// </summary>
    public string? OpenEhrVersion { get; }

    /// <summary>
    /// The raw <c>openehr-audit-details</c> header or, only when that is absent, its legacy spelling
    /// <c>openEHR-AUDIT_DETAILS</c>.
    /// </summary>
    public string? OpenEhrAuditDetails { get; }

    /// <summary>
    /// The media type of the body, from <c>Content-Type</c> without its parameters and in lower case
    /// (<c>application/json</c>, <c>application/xml</c>): the format the server actually answered in. Null when there is no
    /// body or no valid <c>Content-Type</c>.
    /// </summary>
    public string? MediaType { get; }

    /// <summary>
    /// The server's simplified-format warning counts, from the non-standard <c>OpenEhr-Sdt-Warnings</c> header, on any
    /// success; null when the header is absent. Read tolerantly: pairs that cannot be read are skipped, never thrown.
    /// </summary>
    public OpenEhrSdtWarnings? SdtWarnings { get; }

    internal static string? ReadETag(HttpResponseHeaders headers)
    {
        string? value = Raw(headers, "ETag")?.Trim();
        if (value is null)
        {
            return null;
        }

        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;
    }

    // Read without validation: servers send unquoted ETags and custom headers the typed parsers reject.
    private static string? Raw(HttpResponseHeaders headers, string name)
        => headers.NonValidated.TryGetValues(name, out HeaderStringValues values) ? values.ToString() : null;

    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Media types are conventionally lower case (RFC 9110); the value is exposed, not compared.")]
    private static string? Normalize(string? mediaType) => mediaType?.ToLowerInvariant();
}
