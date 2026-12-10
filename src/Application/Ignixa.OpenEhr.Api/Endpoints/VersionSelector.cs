// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// Which version a read selects: the one with <see cref="VersionUid"/> (from the route), the one current at
/// <see cref="AtTime"/> (the <c>version_at_time</c> query parameter) or, with neither, the latest. Both are read on every
/// version read and passed on, so the Application answers a uid given with a time as it documents (400).
/// </summary>
internal sealed record VersionSelector(ObjectVersionId? VersionUid, DateTimeOffset? AtTime)
{
    /// <summary>Reads the selector; a malformed version uid or <c>version_at_time</c> is <see cref="OpenEhrProblem.Invalid"/>.</summary>
    public static OpenEhrResult<VersionSelector> Read(HttpRequest request, string? versionUidText)
    {
        ObjectVersionId? versionUid = null;
        if (versionUidText is not null)
        {
            OpenEhrResult<ObjectVersionId> parsed = EhrRouteParameters.Version(versionUidText, EhrRouteParameters.VersionUid);
            if (!parsed.IsSuccess)
            {
                return parsed.Problem;
            }

            versionUid = parsed.Value;
        }

        return OpenEhrVersionAtTime.TryParse(request, out DateTimeOffset? atTime)
            ? new VersionSelector(versionUid, atTime)
            : new OpenEhrResult<VersionSelector>(OpenEhrVersionAtTime.Invalid);
    }
}
