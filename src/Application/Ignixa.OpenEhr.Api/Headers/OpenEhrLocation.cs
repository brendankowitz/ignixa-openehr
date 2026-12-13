// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Api.Routing;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>
/// Builds the <c>Location</c> of a resource a write created or updated (a <c>201</c>, or the <c>200</c>/<c>204</c> of an
/// update, which locates the new version), as an absolute-path reference under the
/// openEHR base the request used: <c>/tenant/{tenantId}/openehr/v1</c> on the tenant-qualified routes and
/// <c>/openehr/v1</c> on the single-tenant route, after the server's path base. It is never built from the <c>Host</c>
/// header (or any forwarded host), so a client cannot steer it to another origin.
/// </summary>
public static class OpenEhrLocation
{
    /// <summary>
    /// Returns the location of <paramref name="segments"/> under the request's openEHR base. Each segment is one path
    /// segment, percent-encoded but for <c>:</c> and <c>@</c> (so version uids read naturally); <c>.</c> and <c>..</c> are
    /// encoded too, so no segment can walk the path.
    /// </summary>
    /// <exception cref="InvalidOperationException">The endpoint is not tenant-scoped (a programmer error).</exception>
    public static string For(HttpContext context, params string[] segments)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(segments);

        OpenEhrTenantScopeMetadata scope = context.GetEndpoint()?.Metadata.GetMetadata<OpenEhrTenantScopeMetadata>()
            ?? throw new InvalidOperationException("A Location is built only for a tenant-scoped endpoint.");
        var location = new StringBuilder(context.Request.PathBase.ToUriComponent());
        if (scope.RouteQualified)
        {
            location.Append("/tenant/").Append(context.GetTenantContext().TenantId.Value.ToString(CultureInfo.InvariantCulture));
        }

        location.Append(OpenEhrRoutes.SingleTenantBase);
        foreach (string segment in segments)
        {
            location.Append('/').Append(Encode(segment));
        }

        return location.ToString();
    }

    private static string Encode(string segment) => segment switch
    {
        "." => "%2E",
        ".." => "%2E%2E",
        _ => Uri.EscapeDataString(segment).Replace("%3A", ":", StringComparison.Ordinal).Replace("%40", "@", StringComparison.Ordinal),
    };
}
