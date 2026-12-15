// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Where the compose stack is and whether it answers. The configured address is resolved and probed once per process,
/// during test discovery. A stack that cannot be reached (connection failure, DNS failure, timeout) skips the E2E
/// tests; a stack that answers <c>/health/live</c> with a non-success status does not, so the tests run and fail
/// visibly instead of hiding a broken deployment.
/// </summary>
internal static class E2EEnvironment
{
    public const string BaseUrlVariable = "IGNIXA_OPENEHR_E2E_BASEURL";

    private const string DefaultBaseUrl = "http://localhost:18080";
    private const string StartCommand = "docker compose -f deploy/compose.yaml --env-file deploy/.env up -d";

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly Lazy<StackTarget> Resolved = new(() => Resolve(Environment.GetEnvironmentVariable(BaseUrlVariable)));

    /// <summary>Why the tests are skipped, or null when they should run.</summary>
    public static string? SkipReason => Resolved.Value.SkipReason;

    /// <summary>
    /// The server root (scheme, host, port and any path prefix) of a stack that answered its liveness probe successfully.
    /// Every test reaches the stack through this, so it is where an unhealthy stack fails each test with the URL and status.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stack answered <c>/health/live</c> with a non-success status.</exception>
    public static Uri RequireHealthyBaseUri() => RequireHealthy(Resolved.Value);

    internal static Uri RequireHealthy(StackTarget target)
    {
        if (target.UnhealthyReason is { } unhealthy)
        {
            throw new InvalidOperationException(unhealthy);
        }

        return target.BaseUri ?? throw new InvalidOperationException(target.SkipReason ?? "The E2E base address is not usable.");
    }

    /// <summary>Resolves <paramref name="configured"/> (null or blank: the default address) and probes it.</summary>
    internal static StackTarget Resolve(string? configured)
    {
        string text = string.IsNullOrWhiteSpace(configured) ? DefaultBaseUrl : configured.Trim();

        // User info, a query or a fragment would be refused by OpenEhrServiceAddress later, so refuse them here as a skip.
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps)
            || baseUri.UserInfo.Length > 0
            || baseUri.Query.Length > 0
            || baseUri.Fragment.Length > 0)
        {
            return new StackTarget(null, $"{BaseUrlVariable} is not an absolute http or https URL without user info, query or fragment; unset it to use {DefaultBaseUrl}.", null);
        }

        var root = new Uri(baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/'), UriKind.Absolute);
        return Probe(root);
    }

    // Discovery is synchronous (the attribute constructor), so this blocks on one short request, once per process.
    private static StackTarget Probe(Uri root)
    {
        HttpStatusCode status;
        try
        {
            using var http = new HttpClient { Timeout = ProbeTimeout };
            // Headers only: the status line decides, so a body that stalls after a failing status cannot turn it into a timeout (a skip).
            using HttpResponseMessage response = http.GetAsync(
                new Uri(root.AbsoluteUri.TrimEnd('/') + "/health/live"),
                HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
            status = response.StatusCode;
        }
        catch (HttpRequestException exception) when (exception.StatusCode is { } answered)
        {
            status = answered;
        }
        catch (HttpRequestException)
        {
            return Unreachable(root);
        }
        catch (OperationCanceledException)
        {
            return Unreachable(root);
        }

        return (int)status is >= 200 and < 300
            ? new StackTarget(root, null, null)
            : new StackTarget(
                root,
                null,
                $"The openEHR stack at {root} answered GET /health/live with status {(int)status} ({status}): it is up but not healthy, so the E2E tests cannot run. "
                + $"Check the server's logs, or set {BaseUrlVariable} to a healthy stack.");
    }

    private static StackTarget Unreachable(Uri root)
        => new(
            root,
            $"The openEHR stack at {root} is not reachable: GET /health/live failed to connect or did not answer within {ProbeTimeout.TotalSeconds} s. "
            + $"Start it with `{StartCommand}` or set {BaseUrlVariable} to a running stack.",
            null);
}
