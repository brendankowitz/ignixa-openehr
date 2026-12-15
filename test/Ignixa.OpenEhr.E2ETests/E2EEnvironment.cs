// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Where the compose stack is and whether it answers. The configured address is resolved and probed once per process,
/// during test discovery, so every E2E test is skipped (never failed) when no stack is running.
/// </summary>
internal static class E2EEnvironment
{
    public const string BaseUrlVariable = "IGNIXA_OPENEHR_E2E_BASEURL";

    private const string DefaultBaseUrl = "http://localhost:18080";
    private const string StartCommand = "docker compose -f deploy/compose.yaml --env-file deploy/.env up -d";

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly Lazy<Target> Resolved = new(Resolve);

    /// <summary>Why the tests cannot run, or null when the stack answered its liveness probe.</summary>
    public static string? SkipReason => Resolved.Value.SkipReason;

    /// <summary>The server root (scheme, host, port and any path prefix), without a trailing slash.</summary>
    /// <exception cref="InvalidOperationException">The address is unusable; tests are skipped in that case and never get here.</exception>
    public static Uri BaseUri => Resolved.Value.BaseUri ?? throw new InvalidOperationException("The E2E base address is not usable.");

    private static Target Resolve()
    {
        string? configured = Environment.GetEnvironmentVariable(BaseUrlVariable);
        string text = string.IsNullOrWhiteSpace(configured) ? DefaultBaseUrl : configured.Trim();

        // User info, a query or a fragment would be refused by OpenEhrServiceAddress later, so refuse them here as a skip.
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps)
            || baseUri.UserInfo.Length > 0
            || baseUri.Query.Length > 0
            || baseUri.Fragment.Length > 0)
        {
            return new Target(null, $"{BaseUrlVariable} is not an absolute http or https URL without user info, query or fragment; unset it to use {DefaultBaseUrl}.");
        }

        var root = new Uri(baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/'), UriKind.Absolute);
        return new Target(root, Probe(root));
    }

    // Discovery is synchronous (the attribute constructor), so this blocks on one short request, once per process.
    private static string? Probe(Uri root)
    {
        string unreachable = $"The openEHR stack at {root} is not reachable: GET /health/live failed or did not answer within {ProbeTimeout.TotalSeconds} s. "
            + $"Start it with `{StartCommand}` or set {BaseUrlVariable} to a running stack.";

        try
        {
            using var http = new HttpClient { Timeout = ProbeTimeout };
            using HttpResponseMessage response = http.GetAsync(new Uri(root.AbsoluteUri.TrimEnd('/') + "/health/live")).GetAwaiter().GetResult();
            return response.IsSuccessStatusCode
                ? null
                : $"The openEHR stack at {root} answered GET /health/live with status {(int)response.StatusCode}, so it is not healthy. Start it with `{StartCommand}` or set {BaseUrlVariable} to a healthy stack.";
        }
        catch (HttpRequestException)
        {
            return unreachable;
        }
        catch (OperationCanceledException)
        {
            return unreachable;
        }
    }

    private sealed record Target(Uri? BaseUri, string? SkipReason);
}
