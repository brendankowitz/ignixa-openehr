// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>
/// Reads the version uid of an <c>If-Match</c> precondition (ITS-REST 1.1.0 overview, "If-Match and accidental
/// overwrites"): exactly one entity tag, strong (<c>"uid"</c>), weak (<c>W/"uid"</c>) or, as earlier releases sent it,
/// unquoted (<c>uid</c>), whose content is an OBJECT_VERSION_ID. The endpoints that use it require it, so a missing header
/// is <see cref="OpenEhrProblem.Invalid"/> (400) like a malformed one; the messages never quote the header.
/// </summary>
public static class OpenEhrIfMatch
{
    /// <summary>The message when the header is absent.</summary>
    public const string MissingMessage = "The If-Match header is required.";

    /// <summary>The message when the header is not one version uid.</summary>
    public const string MalformedMessage = "The If-Match header is not a single version uid.";

    private const string WeakPrefix = "W/";

    /// <summary>Reads the <c>If-Match</c> header of <paramref name="request"/>.</summary>
    public static OpenEhrResult<ObjectVersionId> From(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Parse(request.Headers.IfMatch);
    }

    /// <summary>Parses the lines of an <c>If-Match</c> header.</summary>
    public static OpenEhrResult<ObjectVersionId> Parse(StringValues values)
    {
        if (values.Count == 0)
        {
            return new OpenEhrProblem.Invalid([MissingMessage]);
        }

        string? uid = values.Count == 1 ? EntityTagContent(values[0]!.Trim()) : null;

        return uid is not null && ObjectVersionId.TryParse(uid, out ObjectVersionId? version)
            ? version
            : new OpenEhrProblem.Invalid([MalformedMessage]);
    }

    private static string? EntityTagContent(string tag)
    {
        bool weak = tag.StartsWith(WeakPrefix, StringComparison.Ordinal);
        string opaque = weak ? tag[WeakPrefix.Length..] : tag;
        if (opaque.Length >= 2 && opaque[0] == '"' && opaque[^1] == '"')
        {
            string content = opaque[1..^1];

            return content.Contains('"', StringComparison.Ordinal) ? null : content;
        }

        // The legacy unquoted form: a bare uid only, never a weak prefix without quotes or a stray quote.
        return !weak && !tag.Contains('"', StringComparison.Ordinal) ? tag : null;
    }
}
