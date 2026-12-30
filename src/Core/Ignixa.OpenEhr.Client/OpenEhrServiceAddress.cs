// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The absolute base URI of an openEHR REST API (<c>{serverRoot}/openehr/v1/</c>, or
/// <c>{serverRoot}/tenant/{tenantId}/openehr/v1/</c> on a multi-tenant Ignixa server). Every request URI is built
/// from it, so an <see cref="HttpClient.BaseAddress"/> on the supplied client has no effect.
/// </summary>
public sealed class OpenEhrServiceAddress
{
    private OpenEhrServiceAddress(Uri baseUri, Uri? templateAdminBaseUri, Uri? adminEhrBaseUri)
    {
        BaseUri = baseUri;
        TemplateAdminBaseUri = templateAdminBaseUri;
        AdminEhrBaseUri = adminEhrBaseUri;
    }

    /// <summary>The API base, always absolute and ending in <c>/openehr/v1/</c>.</summary>
    public Uri BaseUri { get; }

    /// <summary>
    /// <c>{serverRoot}/tenant/{tenantId}/admin/definition/template/adl1.4/</c>, the tenant-admin template routes, which sit
    /// beside <see cref="BaseUri"/> rather than under it; null for <see cref="SingleTenant"/>, because the server maps them
    /// tenant-qualified only.
    /// </summary>
    internal Uri? TemplateAdminBaseUri { get; }

    /// <summary>
    /// <c>{serverRoot}/tenant/{tenantId}/admin/ehr/</c>, the tenant-admin physical delete routes, beside <see cref="BaseUri"/>;
    /// null for <see cref="SingleTenant"/> for the same reason as <see cref="TemplateAdminBaseUri"/>.
    /// </summary>
    internal Uri? AdminEhrBaseUri { get; }

    /// <exception cref="ArgumentException">
    /// <paramref name="serverRoot"/> is not an absolute http(s) URI free of user information, query and fragment, or its path has a
    /// <c>tenant</c> segment, an encoded slash or backslash counting as a separator (use <see cref="ForTenant"/> for a tenant-qualified API).
    /// </exception>
    public static OpenEhrServiceAddress SingleTenant(Uri serverRoot)
    {
        Uri address = Combine(serverRoot, "openehr/v1/");

        // A root that already names a tenant would silently address that tenant through the single-tenant API shape.
        // System.Uri has already decoded escaped unreserved characters, so %74enant is caught too, but it keeps %2F and %5C,
        // which a proxy or server may decode into a separator. The URI is not echoed (see Combine).
        if (Uri.UnescapeDataString(serverRoot.AbsolutePath).Split('/', '\\').Any(segment => segment.Equals("tenant", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException(
                "The server root has a 'tenant' path segment. Pass the root above it to OpenEhrServiceAddress.ForTenant with the tenant id instead.",
                nameof(serverRoot));
        }

        return new(address, templateAdminBaseUri: null, adminEhrBaseUri: null);
    }

    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tenantId"/> is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="serverRoot"/> is not an absolute http(s) URI free of user information, query and fragment.</exception>
    public static OpenEhrServiceAddress ForTenant(Uri serverRoot, int tenantId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tenantId);
        string tenant = string.Create(CultureInfo.InvariantCulture, $"tenant/{tenantId}/");
        return new(
            Combine(serverRoot, tenant + "openehr/v1/"),
            Combine(serverRoot, tenant + "admin/definition/template/adl1.4/"),
            Combine(serverRoot, tenant + "admin/ehr/"));
    }

    private static Uri Combine(Uri serverRoot, string apiPath)
    {
        ArgumentNullException.ThrowIfNull(serverRoot);

        // The URI is deliberately not echoed: user information in it would be a credential.
        if (!serverRoot.IsAbsoluteUri
            || (serverRoot.Scheme != Uri.UriSchemeHttps && serverRoot.Scheme != Uri.UriSchemeHttp)
            || serverRoot.UserInfo.Length > 0
            || serverRoot.Query.Length > 0
            || serverRoot.Fragment.Length > 0)
        {
            throw new ArgumentException("The server root must be an absolute http or https URI without user information, query or fragment.", nameof(serverRoot));
        }

        string root = serverRoot.GetLeftPart(UriPartial.Path);
        return new Uri(root.EndsWith('/', StringComparison.Ordinal) ? root + apiPath : root + "/" + apiPath, UriKind.Absolute);
    }
}
