// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Net.Sockets;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Where the compose stack is and whether it answers. The configured address is resolved and probed once per process,
/// during test discovery, and the outcome is one of three: the tests run against a healthy stack, they are skipped
/// because no stack is there, or they run and fail visibly with a reason.
/// </summary>
/// <remarks>
/// Only a stack that cannot be reached skips: connection refused, host not found, network unreachable, or no status line
/// within the probe timeout. Everything else fails the tests, so a broken deployment or probe is never a false green: a
/// non-2xx status (a redirect included, as redirects are not followed), a malformed or aborted response, a TLS failure,
/// any other exception, and a configured address that is not usable.
/// </remarks>
internal static class E2EEnvironment
{
    public const string BaseUrlVariable = "IGNIXA_OPENEHR_E2E_BASEURL";

    private const string DefaultBaseUrl = "http://localhost:18080";
    private const string StartCommand = "docker compose -f deploy/compose.yaml --env-file deploy/.env up -d";

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly Lazy<StackTarget> Resolved = new(() => Resolve(Environment.GetEnvironmentVariable(BaseUrlVariable)));

    /// <summary>Why the tests are skipped, or null when they should run (and pass or fail).</summary>
    public static string? SkipReason => Resolved.Value.SkipReason;

    /// <summary>
    /// The server root (scheme, host, port and any path prefix) of a stack that answered its liveness probe successfully.
    /// Every test reaches the stack through this, so it is where a failed probe fails each test with its reason.
    /// </summary>
    /// <exception cref="InvalidOperationException">The probe failed or the configured address is unusable.</exception>
    public static Uri RequireHealthyBaseUri() => RequireHealthy(Resolved.Value);

    internal static Uri RequireHealthy(StackTarget target)
    {
        if (target.FailureReason is { } failure)
        {
            throw new InvalidOperationException(failure);
        }

        return target.BaseUri ?? throw new InvalidOperationException(target.SkipReason ?? "The E2E base address is not usable.");
    }

    /// <summary>
    /// Resolves <paramref name="configured"/> and probes it. Null (the variable is absent) means the default address; any
    /// other value, an empty or whitespace-only one included, must be a usable address or it is a configuration error.
    /// </summary>
    /// <param name="configured">The configured address, or null when the variable is absent.</param>
    /// <param name="configureHandler">A test seam: adjusts the probe's handler, for instance to fake a connection failure deterministically.</param>
    internal static StackTarget Resolve(string? configured, Action<SocketsHttpHandler>? configureHandler = null)
    {
        string text = configured is null ? DefaultBaseUrl : configured.Trim();

        // User info, a query or a fragment would be refused by OpenEhrServiceAddress later, so they are invalid here too.
        // The message is fixed: the value may carry a credential.
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps)
            || baseUri.UserInfo.Length > 0
            || baseUri.Query.Length > 0
            || baseUri.Fragment.Length > 0)
        {
            return new StackTarget(null, null, $"{BaseUrlVariable} is set but is not an absolute http or https URL without user info, query or fragment. Fix it, or unset it to use the default address.");
        }

        return Probe(new Uri(baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/'), UriKind.Absolute), configureHandler);
    }

    // Discovery is synchronous (the attribute constructor), so this blocks on one short request, once per process.
    private static StackTarget Probe(Uri root, Action<SocketsHttpHandler>? configureHandler)
    {
        HttpStatusCode status;
        try
        {
            // No redirects, so a 3xx to somewhere healthy cannot count as healthy; no proxy, because the probe asks the
            // stack the user named and a proxy's answer would misclassify reachability; headers only, so a body that
            // stalls after a failing status cannot turn it into a timeout (a skip).
            using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false };
            configureHandler?.Invoke(handler);
            using var http = new HttpClient(handler, disposeHandler: false) { Timeout = ProbeTimeout };
            using HttpResponseMessage response = http
                .GetAsync(new Uri(root.AbsoluteUri.TrimEnd('/') + "/health/live"), HttpCompletionOption.ResponseHeadersRead)
                .GetAwaiter().GetResult();
            status = response.StatusCode;
        }
        catch (OperationCanceledException)
        {
            return Unreachable(root, $"no status line within {ProbeTimeout.TotalSeconds} s");
        }
        catch (HttpRequestException exception) when (IsUnreachable(exception))
        {
            return Unreachable(root, $"connection failed: {exception.HttpRequestError}");
        }
#pragma warning disable CA1031 // The gate runs in test discovery and must not throw: any other failure is reported to every test instead.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            string kind = exception is HttpRequestException request ? request.HttpRequestError.ToString() : exception.GetType().Name;
            return Failed(root, $"GET /health/live failed with {kind}, which is not a missing server (a malformed or aborted response, a TLS failure or another error)");
        }

        return (int)status is >= 200 and < 300
            ? new StackTarget(root, null, null)
            : Failed(root, $"GET /health/live answered with status {(int)status} ({status}); redirects are not followed, so a redirect is not healthy either");
    }

    // Connection refused, host not found (DNS) or network unreachable: nothing is listening there.
    private static bool IsUnreachable(HttpRequestException exception)
    {
        if (exception.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError)
        {
            return true;
        }

        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostNotFound or SocketError.NoData or SocketError.NetworkUnreachable or SocketError.HostUnreachable })
            {
                return true;
            }
        }

        return false;
    }

    private static StackTarget Unreachable(Uri root, string cause)
        => new(
            root,
            $"The openEHR stack at {root} is not reachable ({cause}). Start it with `{StartCommand}` or set {BaseUrlVariable} to a running stack.",
            null);

    private static StackTarget Failed(Uri root, string what)
        => new(
            root,
            null,
            $"The openEHR stack at {root}: {what}. The E2E tests cannot run against it; check the server's logs, or set {BaseUrlVariable} to a healthy stack.");
}
