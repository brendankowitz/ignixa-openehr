// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Where the compose stack's servers are and whether they answer. Each configured address is resolved and probed once
/// per process, during test discovery, and the outcome is one of three: the tests run against a healthy server, they are
/// skipped because no server is there, or they run and fail visibly with a reason. The openEHR stack is probed at
/// <c>/health/live</c>; the FHIR server, which only the FHIR scenarios need, at <c>{base}/metadata</c>.
/// </summary>
/// <remarks>
/// Only a server that cannot be reached skips: connection refused, host not found, network unreachable, or not one byte
/// of a response within the probe timeout. Everything else fails the tests, so a broken deployment or probe is never a
/// false green: a non-2xx status (a redirect included, as redirects are not followed), a response that starts and then
/// stalls before its headers are complete, a malformed or aborted response, a TLS failure, any other exception, and a
/// configured address that is not usable.
/// </remarks>
internal static class E2EEnvironment
{
    public const string BaseUrlVariable = "IGNIXA_OPENEHR_E2E_BASEURL";

    /// <summary>The FHIR server's tenant 1 base as this process reaches it (the host-facing port).</summary>
    public const string FhirBaseUrlVariable = "IGNIXA_OPENEHR_E2E_FHIR_BASEURL";

    /// <summary>The same FHIR base as the openEHR server sees it: its configured <c>SourceBaseUrl</c> for tenant 1.</summary>
    public const string FhirSourceBaseVariable = "IGNIXA_OPENEHR_E2E_FHIR_SOURCEBASE";

    /// <summary>The purge overlay's openEHR server root (deploy/compose.purge.yaml), which authenticates with JwtBearer and has purge keys.</summary>
    public const string PurgeBaseUrlVariable = "IGNIXA_OPENEHR_E2E_PURGE_BASEURL";

    /// <summary>The purge overlay's mock OIDC issuer root as this process reaches it (the host-facing port).</summary>
    public const string OidcBaseUrlVariable = "IGNIXA_OPENEHR_E2E_OIDC_BASEURL";

    private const string DefaultFhirSourceBase = "http://localhost:8081/tenant/1";
    private const string StartCommand = "docker compose -f deploy/compose.yaml --env-file deploy/.env up -d";
    private const string PurgeStartCommand = "docker compose -f deploy/compose.yaml -f deploy/compose.purge.yaml --env-file deploy/.env up -d";

    private static readonly E2EEndpoint OpenEhr = new("openEHR stack", BaseUrlVariable, "http://localhost:18080", "/health/live", StartCommand);
    private static readonly E2EEndpoint Fhir = new("FHIR server", FhirBaseUrlVariable, "http://localhost:18081/tenant/1", "/metadata", StartCommand);
    private static readonly E2EEndpoint Purge = new("openEHR purge server", PurgeBaseUrlVariable, "http://localhost:18083", "/health/live", PurgeStartCommand);
    private static readonly E2EEndpoint Oidc = new("mock OIDC issuer", OidcBaseUrlVariable, "http://localhost:18082", "/isalive", PurgeStartCommand);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly Lazy<StackTarget> Resolved = new(() => Resolve(Environment.GetEnvironmentVariable(BaseUrlVariable)));
    private static readonly Lazy<StackTarget> ResolvedFhir = new(() => ResolveFhir(Environment.GetEnvironmentVariable(FhirBaseUrlVariable)));
    private static readonly Lazy<StackTarget> ResolvedFhirScenario = new(() => ResolveFhirScenario(Resolved.Value, ResolvedFhir.Value, Environment.GetEnvironmentVariable(FhirSourceBaseVariable)));
    private static readonly Lazy<string> ResolvedFhirSourceBase = new(() => ResolveFhirSourceBase(Environment.GetEnvironmentVariable(FhirSourceBaseVariable)));
    private static readonly Lazy<StackTarget> ResolvedOidc = new(() => ResolveOidc(Environment.GetEnvironmentVariable(OidcBaseUrlVariable)));
    private static readonly Lazy<StackTarget> ResolvedPurgeScenario = new(() => ResolvePurgeScenario(ResolvePurge(Environment.GetEnvironmentVariable(PurgeBaseUrlVariable)), ResolvedOidc.Value));

    /// <summary>Why the tests are skipped, or null when they should run (and pass or fail).</summary>
    public static string? SkipReason => Resolved.Value.SkipReason;

    /// <summary>Why the FHIR scenarios are skipped (<see cref="ResolveFhirScenario"/>), or null when they should run.</summary>
    public static string? FhirSkipReason => ResolvedFhirScenario.Value.SkipReason;

    /// <summary>Why the purge scenarios are skipped (<see cref="ResolvePurgeScenario"/>), or null when they should run.</summary>
    public static string? PurgeSkipReason => ResolvedPurgeScenario.Value.SkipReason;

    /// <summary>
    /// The server root (scheme, host, port and any path prefix) of a stack that answered its liveness probe successfully.
    /// Every test reaches the stack through this, so it is where a failed probe fails each test with its reason.
    /// </summary>
    /// <exception cref="InvalidOperationException">The probe failed or the configured address is unusable.</exception>
    public static Uri RequireHealthyBaseUri() => RequireHealthy(Resolved.Value);

    /// <summary>
    /// The FHIR server's tenant 1 base, without a trailing slash, once the FHIR scenarios' whole gate passed
    /// (<see cref="ResolveFhirScenario"/>). Every FHIR scenario reaches the FHIR server through this before anything
    /// else, so it is where any failing part of the gate fails each of them with every reason.
    /// </summary>
    /// <exception cref="InvalidOperationException">A part of the gate failed: a configured address or the source base is unusable, or a probe failed.</exception>
    public static Uri RequireHealthyFhirBaseUri() => RequireHealthy(ResolvedFhirScenario.Value);

    /// <summary>
    /// The FHIR source base as the openEHR server sees it, without a trailing slash: the subject namespace and the
    /// <c>FEEDER_AUDIT</c> system id of everything it ingests from that source. It is not probed: this process may not
    /// reach that address at all.
    /// </summary>
    /// <exception cref="InvalidOperationException">The configured value is unusable.</exception>
    public static string RequireFhirSourceBase() => ResolvedFhirSourceBase.Value;

    /// <summary>
    /// The purge server's root, once the purge scenarios' gate passed (<see cref="ResolvePurgeScenario"/>): every purge
    /// scenario reaches the purge server through this first, so a failing part of the gate fails each of them.
    /// </summary>
    /// <exception cref="InvalidOperationException">A part of the gate failed: a configured address is unusable, or a probe failed.</exception>
    public static Uri RequireHealthyPurgeBaseUri() => RequireHealthy(ResolvedPurgeScenario.Value);

    /// <summary>The mock OIDC issuer's root; healthy whenever <see cref="RequireHealthyPurgeBaseUri"/> returned.</summary>
    /// <exception cref="InvalidOperationException">The probe failed or the configured address is unusable.</exception>
    public static Uri RequireHealthyOidcBaseUri()
    {
        RequireHealthyPurgeBaseUri();
        return RequireHealthy(ResolvedOidc.Value);
    }

    internal static Uri RequireHealthy(StackTarget target)
    {
        if (target.FailureReason is { } failure)
        {
            throw new InvalidOperationException(failure);
        }

        return target.BaseUri ?? throw new InvalidOperationException(target.SkipReason ?? "The E2E base address is not usable.");
    }

    /// <summary>
    /// Resolves the openEHR stack's <paramref name="configured"/> address and probes it. Null (the variable is absent)
    /// means the default address; any other value, an empty or whitespace-only one included, must be a usable address or
    /// it is a configuration error.
    /// </summary>
    /// <param name="configured">The configured address, or null when the variable is absent.</param>
    /// <param name="configureHandler">A test seam: adjusts the probe's handler, for instance to fake a connection failure deterministically.</param>
    internal static StackTarget Resolve(string? configured, Action<SocketsHttpHandler>? configureHandler = null)
        => Resolve(OpenEhr, configured, configureHandler);

    /// <summary>Resolves the FHIR server's <paramref name="configured"/> base and probes it, with the rules of <see cref="Resolve(string?, Action{SocketsHttpHandler}?)"/>.</summary>
    internal static StackTarget ResolveFhir(string? configured, Action<SocketsHttpHandler>? configureHandler = null)
        => Resolve(Fhir, configured, configureHandler);

    /// <summary>Resolves the purge server's <paramref name="configured"/> root and probes it, with the rules of <see cref="Resolve(string?, Action{SocketsHttpHandler}?)"/>.</summary>
    internal static StackTarget ResolvePurge(string? configured, Action<SocketsHttpHandler>? configureHandler = null)
        => Resolve(Purge, configured, configureHandler);

    /// <summary>Resolves the mock OIDC issuer's <paramref name="configured"/> root and probes it, with the rules of <see cref="Resolve(string?, Action{SocketsHttpHandler}?)"/>.</summary>
    internal static StackTarget ResolveOidc(string? configured, Action<SocketsHttpHandler>? configureHandler = null)
        => Resolve(Oidc, configured, configureHandler);

    /// <summary>
    /// Resolves the FHIR source base openEHR sees: null (the variable is absent) means the compose default, and anything
    /// else must be an absolute http or https URL without user info, query or fragment.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value is set but unusable; the message names the variable and never the value.</exception>
    internal static string ResolveFhirSourceBase(string? configured)
        => ParseBase(configured ?? DefaultFhirSourceBase)
            ?? throw new InvalidOperationException(InvalidSetting(FhirSourceBaseVariable));

    /// <summary>
    /// The gate of the FHIR scenarios, which need the openEHR stack, the FHIR server and the FHIR source base. Every part
    /// is evaluated, whatever another part's outcome, and nothing is skipped while any part fails: the failure lists every
    /// configuration error (the openEHR and FHIR addresses, then the source base), then every failed probe (openEHR, then
    /// FHIR). Only when nothing fails do the reasons of the servers that cannot be reached skip the scenarios.
    /// </summary>
    /// <param name="openEhr">The resolved and probed openEHR stack.</param>
    /// <param name="fhir">The resolved and probed FHIR server; its base is the gate's.</param>
    /// <param name="configuredSourceBase">The configured FHIR source base, or null when the variable is absent.</param>
    internal static StackTarget ResolveFhirScenario(StackTarget openEhr, StackTarget fhir, string? configuredSourceBase)
    {
        string? sourceBaseError = ParseBase(configuredSourceBase ?? DefaultFhirSourceBase) is null ? InvalidSetting(FhirSourceBaseVariable) : null;
        return Combine(fhir.BaseUri, sourceBaseError, openEhr, fhir);
    }

    /// <summary>
    /// The gate of the purge scenarios, which need the purge server and the mock OIDC issuer of the purge overlay, with the
    /// rules of <see cref="ResolveFhirScenario"/>: every configuration error, then every failed probe (purge server, then
    /// issuer), fail. Unlike the FHIR gate, an unreachable endpoint fails when the other endpoint is healthy;
    /// skipping requires both endpoints to be unreachable.
    /// </summary>
    /// <param name="purge">The resolved and probed purge server; its root is the gate's.</param>
    /// <param name="oidc">The resolved and probed mock OIDC issuer.</param>
    internal static StackTarget ResolvePurgeScenario(StackTarget purge, StackTarget oidc)
    {
        StackTarget gate = Combine(purge.BaseUri, settingError: null, purge, oidc);
        return gate.SkipReason is { } unavailable && (purge.SkipReason is null || oidc.SkipReason is null)
            ? new StackTarget(gate.BaseUri, SkipReason: null, FailureReason: unavailable)
            : gate;
    }

    // A gate over several servers: their configuration errors and one more setting's, then their failed probes; or, when
    // nothing fails, the skip reasons of those that cannot be reached.
    private static StackTarget Combine(Uri? baseUri, string? settingError, params StackTarget[] parts)
    {
        string[] failures =
        [
            .. parts.Select(ConfigurationError).Append(settingError).OfType<string>(),
            .. parts.Select(ProbeFailure).OfType<string>(),
        ];
        if (failures.Length > 0)
        {
            return new StackTarget(baseUri, null, string.Join(" ", failures));
        }

        string[] skips = [.. parts.Select(part => part.SkipReason).OfType<string>()];
        return new StackTarget(baseUri, skips.Length > 0 ? string.Join(" ", skips) : null, null);
    }

    // A target without a base had an unusable configured address; one with a base and a failure failed its probe.
    private static string? ConfigurationError(StackTarget target) => target.BaseUri is null ? target.FailureReason : null;

    private static string? ProbeFailure(StackTarget target) => target.BaseUri is null ? null : target.FailureReason;

    private static StackTarget Resolve(E2EEndpoint endpoint, string? configured, Action<SocketsHttpHandler>? configureHandler)
    {
        // The message is fixed: the value may carry a credential.
        return ParseBase(configured ?? endpoint.DefaultUrl) is { } root
            ? Probe(endpoint, new Uri(root, UriKind.Absolute), configureHandler)
            : new StackTarget(null, null, InvalidSetting(endpoint.Variable));
    }

    // User info, a query or a fragment would be refused by OpenEhrServiceAddress later, so they are invalid here too. The
    // result is canonical (System.Uri's form), keeps any path prefix and has no trailing slash.
    private static string? ParseBase(string configured)
    {
        if (!Uri.TryCreate(configured.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0)
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    private static string InvalidSetting(string variable)
        => $"{variable} is set but is not an absolute http or https URL without user info, query or fragment. Fix it, or unset it to use the default address.";

    // Discovery is synchronous (the attribute constructor), so this blocks on one short request, once per process.
    private static StackTarget Probe(E2EEndpoint endpoint, Uri root, Action<SocketsHttpHandler>? configureHandler)
    {
        HttpStatusCode status;

        // The probe's one connection (a fresh handler makes exactly one), tracked so that a timeout can tell silence from
        // a response that started and stalled.
        ReadTrackingStream? connection = null;
        try
        {
            // No redirects, so a 3xx to somewhere healthy cannot count as healthy; no proxy, because the probe asks the
            // server the user named and a proxy's answer would misclassify reachability; headers only, so a body that
            // stalls after a failing status cannot turn it into a timeout (a skip).
            using var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                ConnectCallback = async (context, cancellationToken) => connection = new ReadTrackingStream(await ConnectAsync(context.DnsEndPoint, cancellationToken)),
            };
            configureHandler?.Invoke(handler);
            using var http = new HttpClient(handler, disposeHandler: false) { Timeout = ProbeTimeout };
            using HttpResponseMessage response = http
                .GetAsync(new Uri(root.AbsoluteUri.TrimEnd('/') + endpoint.ProbePath), HttpCompletionOption.ResponseHeadersRead)
                .GetAwaiter().GetResult();
            status = response.StatusCode;
        }
        catch (OperationCanceledException)
        {
            // Any byte from the server is an answer, so only silence is a missing server.
            return connection is { AnyByteRead: true }
                ? Failed(endpoint, root, $"GET {endpoint.ProbePath} started a response but did not complete its status line and headers within {ProbeTimeout.TotalSeconds} s: the server stalled")
                : Unreachable(endpoint, root, $"no response byte within {ProbeTimeout.TotalSeconds} s");
        }
        catch (HttpRequestException exception) when (IsUnreachable(exception))
        {
            return Unreachable(endpoint, root, $"connection failed: {exception.HttpRequestError}");
        }
#pragma warning disable CA1031 // The gate runs in test discovery and must not throw: any other failure is reported to every test instead.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            string kind = exception is HttpRequestException request ? request.HttpRequestError.ToString() : exception.GetType().Name;
            return Failed(endpoint, root, $"GET {endpoint.ProbePath} failed with {kind}, which is not a missing server (a malformed or aborted response, a TLS failure or another error)");
        }

        return (int)status is >= 200 and < 300
            ? new StackTarget(root, null, null)
            : Failed(endpoint, root, $"GET {endpoint.ProbePath} answered with status {(int)status} ({status}); redirects are not followed, so a redirect is not healthy either");
    }

    // What SocketsHttpHandler does without a ConnectCallback: a dual-mode TCP socket connected to the host and port.
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The NetworkStream owns the socket once made, and the socket is disposed if connecting fails.")]
    private static async ValueTask<Stream> ConnectAsync(DnsEndPoint endPoint, CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(endPoint, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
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

    private static StackTarget Unreachable(E2EEndpoint endpoint, Uri root, string cause)
        => new(
            root,
            $"The {endpoint.Name} at {root} is not reachable ({cause}). Start it with `{endpoint.StartCommand}` or set {endpoint.Variable} to a running {endpoint.Name}.",
            null);

    private static StackTarget Failed(E2EEndpoint endpoint, Uri root, string what)
        => new(
            root,
            null,
            $"The {endpoint.Name} at {root}: {what}. The E2E tests cannot run against it; check the server's logs, or set {endpoint.Variable} to a healthy {endpoint.Name}.");
}
