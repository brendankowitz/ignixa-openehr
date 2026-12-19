// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The server rejected a request (a non-2xx status), answered it in a way the openEHR REST API does not allow
/// (an unexpected 2xx status or an unreadable body), or sent a body too large to read; <see cref="Reason"/> says which.
/// </summary>
/// <remarks>
/// <see cref="Exception.Message"/> names only the method, the status and the <see cref="Reason"/>: request URIs,
/// identifiers, tokens and the server's own text can carry patient data or secrets, so they never reach it or
/// <see cref="Exception.ToString"/>. For the same reason an unreadable body's parse failure is not kept as the
/// <see cref="Exception.InnerException"/>: its message quotes the server's property names and values.
/// The server's text is available through <see cref="ServerMessage"/> and <see cref="Errors"/> for callers that
/// decide where it may be logged.
/// </remarks>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every instance must carry the HTTP status; only the client creates it.")]
public sealed class OpenEhrApiException : Exception
{
    private OpenEhrApiException(string message, OpenEhrFailureReason reason, OpenEhrResponse metadata)
        : base(message)
    {
        Reason = reason;
        StatusCode = metadata.StatusCode;
        ETag = metadata.ETag;
    }

    public HttpStatusCode StatusCode { get; }

    public OpenEhrFailureReason Reason { get; }

    /// <summary>The <c>message</c> of an openEHR error body, or null when the body had none.</summary>
    public string? ServerMessage { get; private init; }

    /// <summary>The numeric <c>code</c> of an openEHR error body, or null when the body had none.</summary>
    public int? Code { get; private init; }

    /// <summary>The body's coded <c>errors</c> and plain <c>validationErrors</c>, in order.</summary>
    public IReadOnlyList<OpenEhrErrorDetail> Errors { get; private init; } = [];

    /// <summary>
    /// The name of the unsupported AQL feature an openEHR error body reports in its top-level <c>unsupportedFeature</c> string, or
    /// null when it has none or the value is not a string. Like the other details it is not part of <see cref="Exception.Message"/>.
    /// </summary>
    public string? UnsupportedFeature { get; private init; }

    /// <summary>The unwrapped ETag of the error response: on 412 Precondition Failed, the current version uid.</summary>
    public string? ETag { get; }

    internal static OpenEhrApiException Rejected(HttpMethod method, OpenEhrResponse metadata, byte[] body)
    {
        ReadErrorBody(body, out string? message, out int? code, out IReadOnlyList<OpenEhrErrorDetail> errors, out string? unsupportedFeature);
        return new OpenEhrApiException(Describe("rejected the", method, metadata.StatusCode, "."), OpenEhrFailureReason.Rejected, metadata)
        {
            ServerMessage = message,
            Code = code,
            Errors = errors,
            UnsupportedFeature = unsupportedFeature,
        };
    }

    internal static OpenEhrApiException UnexpectedStatus(HttpMethod method, OpenEhrResponse metadata)
        => new(Describe(InvalidResponse, method, metadata.StatusCode, ": the request does not allow that status."), OpenEhrFailureReason.UnexpectedStatus, metadata);

    internal static OpenEhrApiException UnreadableBody(HttpMethod method, OpenEhrResponse metadata)
        => new(Describe(InvalidResponse, method, metadata.StatusCode, ": the body could not be read as the expected representation."), OpenEhrFailureReason.UnreadableBody, metadata);

    internal static OpenEhrApiException BodyTooLarge(HttpMethod method, OpenEhrResponse metadata)
        => new(Describe("sent a body larger than the HttpClient's MaxResponseContentBufferSize in answer to the", method, metadata.StatusCode, "."), OpenEhrFailureReason.BodyTooLarge, metadata);

    private const string InvalidResponse = "sent an invalid response to the";

    private static string Describe(string what, HttpMethod method, HttpStatusCode status, string detail)
        => string.Create(CultureInfo.InvariantCulture, $"The openEHR server {what} {method.Method} request with status {(int)status} ({status}){detail}");

    // Error bodies are best effort: a proxy's HTML page, a non-openEHR JSON shape or a string that is not valid Unicode
    // yields no details, not a new failure. Details are all or nothing, so a malformed body never shows a partial picture.
    private static void ReadErrorBody(byte[] body, out string? message, out int? code, out IReadOnlyList<OpenEhrErrorDetail> errors, out string? unsupportedFeature)
    {
        message = null;
        code = null;
        errors = [];
        unsupportedFeature = null;
        if (body.Length == 0)
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            string? readMessage = null;
            if (root.TryGetProperty("message", out JsonElement m) && m.ValueKind == JsonValueKind.String)
            {
                readMessage = RestJson.StringValue(m);
            }

            int? readCode = null;
            if (root.TryGetProperty("code", out JsonElement c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out int number))
            {
                readCode = number;
            }

            var details = new List<OpenEhrErrorDetail>();
            if (root.TryGetProperty("errors", out JsonElement coded) && coded.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in coded.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("value", out JsonElement value) && value.ValueKind == JsonValueKind.String)
                    {
                        details.Add(new OpenEhrErrorDetail(RestJson.StringValue(value), CodeString(item)));
                    }
                }
            }

            if (root.TryGetProperty("validationErrors", out JsonElement plain) && plain.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in plain.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        details.Add(new OpenEhrErrorDetail(RestJson.StringValue(item), null));
                    }
                }
            }

            string? readFeature = null;
            if (root.TryGetProperty("unsupportedFeature", out JsonElement feature) && feature.ValueKind == JsonValueKind.String)
            {
                readFeature = RestJson.StringValue(feature);
            }

            message = readMessage;
            code = readCode;
            errors = details;
            unsupportedFeature = readFeature;
        }
        catch (JsonException)
        {
            // Not JSON, or a string that is not valid Unicode: no details.
        }
    }

    private static string? CodeString(JsonElement item)
        => item.TryGetProperty("defining_code", out JsonElement definingCode)
            && definingCode.ValueKind == JsonValueKind.Object
            && definingCode.TryGetProperty("code_string", out JsonElement codeString)
            && codeString.ValueKind == JsonValueKind.String
                ? RestJson.StringValue(codeString)
                : null;
}
