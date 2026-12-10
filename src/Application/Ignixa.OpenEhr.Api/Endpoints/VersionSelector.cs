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
/// <see cref="AtTime"/> (the <c>version_at_time</c> query parameter) or, with neither, the latest.
/// </summary>
/// <remarks>
/// <c>version_at_time</c> is read only where the spec declares it. <see cref="Read"/> reads it next to a route's version
/// uid (<c>/ehr_status/{version_uid}</c>), so the Application answers a uid given with a time as it documents (400);
/// <see cref="ByUid"/> ignores it (<c>/versioned_*/version/{version_uid}</c>, which selects by uid alone).
/// </remarks>
internal sealed record VersionSelector(ObjectVersionId? VersionUid, DateTimeOffset? AtTime)
{
    /// <summary>
    /// Reads the route's version uid, when it has one, and <c>version_at_time</c>; either malformed is
    /// <see cref="OpenEhrProblem.Invalid"/>.
    /// </summary>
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

    /// <summary>Reads the route's version uid alone; a malformed one is <see cref="OpenEhrProblem.Invalid"/>.</summary>
    public static OpenEhrResult<VersionSelector> ByUid(string versionUidText)
    {
        OpenEhrResult<ObjectVersionId> parsed = EhrRouteParameters.Version(versionUidText, EhrRouteParameters.VersionUid);

        return parsed.IsSuccess ? new VersionSelector(parsed.Value, AtTime: null) : parsed.Problem;
    }
}
