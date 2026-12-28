// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The purge overlay as the purge tests see it: a bearer token from its mock issuer, a client of its openEHR server, and
/// this run's template there. The tests send purge requests only for EHRs they create on the overlay server.
/// </summary>
internal static class E2EPurgeStack
{
    /// <summary>The purge server's one tenant, which the issuer's tokens carry as <c>tenant_id</c>.</summary>
    public const int Tenant = 1;

    // The purge server discovers the issuer as http://oidc:8080/e2e on the compose network, and the mock issuer writes the
    // request's Host into a token's iss, so a token asked for through the host port must name that host to be accepted.
    private const string IssuerHost = "oidc:8080";

    // Templates are per server; this run's id is new, so one upload per run, like E2EStack's.
    private static readonly Lazy<Task> TemplateReady = new(async () =>
    {
        string token = await TokenAsync(CancellationToken.None);
        await Client(token).UploadTemplateAsync(E2EData.TemplateXml());
    });

    /// <summary>
    /// A client of the purge server for tenant 1 that sends <paramref name="token"/>, or no token when it is null.
    /// Plain HTTP is allowed for bearer tokens only on loopback, where the purge overlay publishes its port.
    /// </summary>
    public static OpenEhrClient Client(string? token) => Client(E2EEnvironment.RequireHealthyPurgeBaseUri(), token);

    internal static OpenEhrClient Client(Uri purgeBaseUri, string? token)
    {
        OpenEhrServiceAddress address = OpenEhrServiceAddress.ForTenant(purgeBaseUri, Tenant);
        bool isHttp = purgeBaseUri.Scheme == Uri.UriSchemeHttp;
        bool allowLoopbackHttp = isHttp && purgeBaseUri.IsLoopback;
        if (token is not null && !AllowsCredentialTransport(purgeBaseUri))
        {
            throw new InvalidOperationException(
                $"{E2EEnvironment.PurgeBaseUrlVariable} must use HTTPS or loopback HTTP when sending a bearer token.");
        }

        // The shared transport bypasses proxies and does not follow redirects away from the checked URL.
        return new(E2EStack.Http, address, _ => ValueTask.FromResult(token), allowInsecureCredentialTransport: allowLoopbackHttp);
    }

    /// <summary>A fresh access token from the mock issuer: subject <c>e2e-purge-admin</c>, tenant 1, role <c>openehr.admin</c>.</summary>
    public static Task<string> TokenAsync(CancellationToken cancellationToken)
        => TokenAsync(E2EEnvironment.RequireHealthyOidcBaseUri(), E2EStack.Http, cancellationToken);

    internal static async Task<string> TokenAsync(Uri oidcBaseUri, HttpClient http, CancellationToken cancellationToken)
    {
        if (!AllowsCredentialTransport(oidcBaseUri))
        {
            throw new InvalidOperationException(
                $"{E2EEnvironment.OidcBaseUrlVariable} must use HTTPS or loopback HTTP when requesting a token.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(oidcBaseUri.AbsoluteUri.TrimEnd('/') + "/e2e/token"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = "e2e",
                ["client_secret"] = "e2e",
                ["scope"] = "openehr",
            }),
        };
        request.Headers.Host = IssuerHost;

        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue($"the mock issuer answered {(int)response.StatusCode} to the token request");
        using JsonDocument document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("access_token").GetString().ShouldNotBeNull();
    }

    private static bool AllowsCredentialTransport(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);

    /// <summary>Uploads this run's template (<see cref="E2EData.TemplateId"/>) to the purge server on first use.</summary>
    public static Task EnsureTemplateAsync() => TemplateReady.Value;

    /// <summary>A raw GET of <paramref name="pathAfterRoot"/> (no leading slash) on the purge server, without a token.</summary>
    public static Task<HttpResponseMessage> GetRawAsync(string pathAfterRoot, CancellationToken cancellationToken)
        => E2EStack.Http.GetAsync(new Uri(E2EEnvironment.RequireHealthyPurgeBaseUri().AbsoluteUri.TrimEnd('/') + "/" + pathAfterRoot), cancellationToken);
}
