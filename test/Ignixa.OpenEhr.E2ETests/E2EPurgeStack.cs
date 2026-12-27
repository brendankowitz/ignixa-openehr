// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The purge overlay as the purge tests see it: a bearer token from its mock issuer, a client of its openEHR server, and
/// this run's template there. The tests own every EHR they purge: each creates its own on this server, which has its
/// own database (<c>IgnixaOpenEhrPurge</c>), so nothing the main stack or another run holds is ever deleted.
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
    /// A client of the purge server for tenant 1 that sends <paramref name="token"/>, or no token when it is null. The
    /// token goes over plain HTTP to the loopback port only (deploy/compose.purge.yaml publishes it on 127.0.0.1).
    /// </summary>
    public static OpenEhrClient Client(string? token) => new(
        E2EStack.Http,
        OpenEhrServiceAddress.ForTenant(E2EEnvironment.RequireHealthyPurgeBaseUri(), Tenant),
        _ => ValueTask.FromResult(token),
        allowInsecureCredentialTransport: true);

    /// <summary>A fresh access token from the mock issuer: subject <c>e2e-purge-admin</c>, tenant 1, role <c>openehr.admin</c>.</summary>
    public static async Task<string> TokenAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(E2EEnvironment.RequireHealthyOidcBaseUri().AbsoluteUri.TrimEnd('/') + "/e2e/token"))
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

        using HttpResponseMessage response = await E2EStack.Http.SendAsync(request, cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue($"the mock issuer answered {(int)response.StatusCode} to the token request");
        using JsonDocument document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("access_token").GetString().ShouldNotBeNull();
    }

    /// <summary>Uploads this run's template (<see cref="E2EData.TemplateId"/>) to the purge server on first use.</summary>
    public static Task EnsureTemplateAsync() => TemplateReady.Value;

    /// <summary>A raw GET of <paramref name="pathAfterRoot"/> (no leading slash) on the purge server, without a token.</summary>
    public static Task<HttpResponseMessage> GetRawAsync(string pathAfterRoot, CancellationToken cancellationToken)
        => E2EStack.Http.GetAsync(new Uri(E2EEnvironment.RequireHealthyPurgeBaseUri().AbsoluteUri.TrimEnd('/') + "/" + pathAfterRoot), cancellationToken);
}
