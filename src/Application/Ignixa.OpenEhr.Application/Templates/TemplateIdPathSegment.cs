// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Whether a template id can be addressed as the single path segment of <c>GET /definition/template/adl1.4/{template_id}</c>.
/// A template stored under an id that cannot would be listed but never be readable, so upload refuses it
/// (<see cref="UploadTemplateHandler"/>). An id cannot when, percent-encoded, it does not reach the route as itself:
/// <list type="bullet">
/// <item>it contains <c>/</c> or <c>\</c>: ASP.NET Core does not decode <c>%2F</c> in a path segment, so the route value
/// is not the id, and Kestrel and proxies may turn <c>\</c> into <c>/</c>, splitting the segment;</item>
/// <item>it is <c>.</c> or <c>..</c>: Kestrel and proxies normalise dot segments away, encoded or not;</item>
/// <item>it contains a control character (<see cref="char.IsControl(char)"/>: U+0000 to U+001F and U+007F to U+009F):
/// Kestrel rejects one in the request target, encoded or not.</item>
/// </list>
/// Every other id round-trips percent-encoded: spaces, <c>%</c>, <c>?</c>, <c>#</c>, non-ASCII characters and surrogate
/// pairs included.
/// </summary>
internal static class TemplateIdPathSegment
{
    /// <summary>Returns whether <paramref name="templateId"/> round-trips as one route segment (see the type).</summary>
    public static bool CanRoundTrip(string templateId) =>
        templateId is not ("." or "..")
        && templateId.AsSpan().IndexOfAny('/', '\\') < 0
        && !templateId.Any(char.IsControl);
}
