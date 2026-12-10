// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Whether a template id meets the upload policy for being addressed reliably as the single path segment of
/// <c>GET /definition/template/adl1.4/{template_id}</c>. Upload refuses an id that does not
/// (<see cref="UploadTemplateHandler"/>): one that cannot reach the route as itself (required), or one that may not
/// across clients, proxies and servers (conservative policy). An id fails the policy for any of these reasons:
/// <list type="bullet">
/// <item>it contains <c>/</c>: ASP.NET Core does not decode <c>%2F</c> in a path segment, so the route value is not the
/// id;</item>
/// <item>it is <c>.</c> or <c>..</c>: clients, proxies and servers may normalise dot segments away, encoded or not;</item>
/// <item>it contains <c>\</c> or a control character (<see cref="char.IsControl(char)"/>: U+0000 to U+001F and U+007F
/// to U+009F): these are refused as a conservative policy because proxies and clients may turn <c>\</c> into
/// <c>/</c>, and control characters cannot appear raw in a request target and are unsafe in logs and headers even when
/// an encoded form would decode.</item>
/// </list>
/// Every other id has the shape to round-trip percent-encoded: spaces, <c>%</c>, <c>?</c>, <c>#</c>, non-ASCII
/// characters and surrogate pairs included. An accepted id is not guaranteed to fit the server's request-line limit
/// (Kestrel's default is 8 KiB, and the encoded id counts against it, as does the rest of the target): upload bounds the
/// id's UTF-8 length by <see cref="OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes"/>, which the route also reads.
/// </summary>
internal static class TemplateIdPathSegment
{
    /// <summary>Returns whether <paramref name="templateId"/> meets the path-segment policy (see the type).</summary>
    public static bool CanRoundTrip(string templateId) =>
        templateId is not ("." or "..")
        && templateId.AsSpan().IndexOfAny('/', '\\') < 0
        && !templateId.Any(char.IsControl);
}
