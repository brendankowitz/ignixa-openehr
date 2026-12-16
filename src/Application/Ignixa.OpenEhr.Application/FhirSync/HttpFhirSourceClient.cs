// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The HTTP <see cref="IFhirSourceClient"/>: GETs from each tenant's FHIR source with the tenant's
/// <see cref="FhirSyncTenant"/> configuration, over two <see cref="HttpClient"/>s whose handlers it owns: one for
/// <c>https</c>, through the system's proxy, and one for plaintext (loopback) requests, which never uses a proxy.
/// </summary>
/// <remarks>
/// <para>
/// Trust boundary. A request is sent only to a URI under the tenant's source base URL
/// (<see cref="FhirSyncTenant.IsUnderSourceBase"/>), which the settings guarantee uses <c>https</c> unless its host is
/// loopback. Redirects are never followed (the handler's <c>AllowAutoRedirect</c> is off): any 3xx answer is
/// <see cref="Redirected"/>, so a credential never travels to another origin and the base check cannot be bypassed.
/// The handler sends no cookies and asks for no compression, so the byte bound applies to what the source sent. A
/// plaintext request (the source or the token endpoint on a loopback host) goes straight to it: through a proxy its
/// credentials (a bearer token, a client secret) would leave the machine unencrypted. An <c>https</c> request may go
/// through the system's proxy, which only tunnels it (<c>CONNECT</c>) and sees none of it.
/// </para>
/// <para>
/// Bounds. Each request, and each token request, has the tenant's <c>RequestTimeout</c> (a timeout is a typed failure; a
/// cancellation of the caller's token is thrown). A success body is read as a stream and the read is abandoned, closing
/// the connection, once it would exceed <c>MaxResponseBytes</c>, or before reading when the declared length does: the
/// read is <see cref="FhirSourceRead.TooLarge"/>. The
/// body of any other answer is not read. An abandoned response is not drained (<c>MaxResponseDrainSize</c> is 0): its
/// connection is closed. The run's own timeout is the caller's, through the token it passes.
/// </para>
/// <para>
/// Credentials. <see cref="FhirSyncAuthMode.Bearer"/> sends the configured token. <see cref="FhirSyncAuthMode.ClientCredentials"/>
/// POSTs <c>grant_type=client_credentials</c>, <c>client_id</c>, <c>client_secret</c> and <c>scope</c> (when set) as a
/// form to the token endpoint, reads <c>access_token</c> (an RFC 6750 <c>b64token</c>), <c>token_type</c> (Bearer) and
/// <c>expires_in</c> (seconds, a number or digits; optional) from a JSON body of at most 64 KiB and depth 8, and caches
/// the token per tenant until a minute before it expires (a token without <c>expires_in</c>, or living a minute or less,
/// is used for one request). A 401 from the source renews the token and retries once; a second 401 is
/// <see cref="Unauthorized"/>. Concurrent reads of one tenant may each fetch a token; both are valid. No credential, header,
/// URL or response content appears in any result: every other failure is one of the fixed sentences below. The client does
/// not log.
/// </para>
/// </remarks>
public sealed class HttpFhirSourceClient : IFhirSourceClient, IDisposable
{
    public const string OutsideBase = "The request is not under the FHIR source's configured base URL, so the sync job does not send it.";
    public const string Redirected = "The FHIR source answered with a redirect, which the sync job does not follow.";
    public const string TimedOut = "The FHIR source did not answer within the request timeout.";
    public const string Unreachable = "The FHIR source could not be reached, or broke off its response.";
    public const string Unauthorized = "The FHIR source refused the sync job's credentials.";
    public const string TokenNotIssued = "The token endpoint did not issue a usable access token.";
    public const string TokenTimedOut = "The token endpoint did not answer within the request timeout.";
    public const string TokenUnreachable = "The token endpoint could not be reached, or broke off its response.";

    private const string FhirJson = "application/fhir+json";
    private const string Json = "application/json";
    private const string BearerScheme = "Bearer";
    private const int MaxTokenResponseBytes = 64 * 1024;
    private const int ReadChunkBytes = 16 * 1024;

    private static readonly TimeSpan TokenRenewalMargin = TimeSpan.FromSeconds(60);
    private static readonly JsonDocumentOptions TokenJsonOptions = new() { MaxDepth = 8 };

    private readonly HttpClient _https;
    private readonly HttpClient _plaintext;
    private readonly FhirSyncSettings _settings;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<TenantId, CachedToken> _tokens = new();

    /// <summary>Initializes a new instance of the <see cref="HttpFhirSourceClient"/> class.</summary>
    /// <param name="settings">The sync settings of every tenant.</param>
    /// <param name="timeProvider">The clock of the token cache and the request timeouts.</param>
    public HttpFhirSourceClient(FhirSyncSettings settings, TimeProvider timeProvider)
        : this(settings, timeProvider, proxy: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="HttpFhirSourceClient"/> class.</summary>
    /// <param name="settings">The sync settings of every tenant.</param>
    /// <param name="timeProvider">The clock of the token cache and the request timeouts.</param>
    /// <param name="proxy">
    /// The proxy of <c>https</c> requests; null for the system's (<see cref="HttpClient.DefaultProxy"/>). The plaintext
    /// handler is given it too but has <c>UseProxy</c> off, so it never consults it: a test can hand both handlers one
    /// proxy and see that only <c>https</c> requests reach it.
    /// </param>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Each HttpClient owns its handler (disposeHandler: true) and is disposed by Dispose.")]
    internal HttpFhirSourceClient(FhirSyncSettings settings, TimeProvider timeProvider, IWebProxy? proxy)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _settings = settings;
        _timeProvider = timeProvider;
        _https = new HttpClient(CreateHandler(useProxy: true, proxy), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _plaintext = new HttpClient(CreateHandler(useProxy: false, proxy), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private enum Failure
    {
        None,
        Redirect,
        TooLarge,
        TimedOut,
        Unreachable,
    }

    /// <summary>The fixed sentence of a status other than success, 401, 404 or 410 (or a 3xx): it names the status alone.</summary>
    public static string UnexpectedStatus(int status) =>
        string.Create(CultureInfo.InvariantCulture, $"The FHIR source answered with HTTP status {status}.");

    /// <inheritdoc />
    public async Task<FhirSourceRead> GetAsync(TenantId tenantId, Uri requestUri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requestUri);
        if (!_settings.TryGetTenant(tenantId, out FhirSyncTenant? tenant))
        {
            throw new ArgumentException("The tenant has no FHIR sync configuration.", nameof(tenantId));
        }

        if (!tenant.IsUnderSourceBase(requestUri))
        {
            return new FhirSourceRead.Failed(OutsideBase);
        }

        Attempt attempt = await GetOnceAsync(tenant, requestUri, renewToken: false, cancellationToken).ConfigureAwait(false);
        if (attempt.Unauthorized && tenant.Auth.Mode == FhirSyncAuthMode.ClientCredentials)
        {
            attempt = await GetOnceAsync(tenant, requestUri, renewToken: true, cancellationToken).ConfigureAwait(false);
        }

        return attempt.Read ?? new FhirSourceRead.Failed(Unauthorized);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _https.Dispose();
        _plaintext.Dispose();
    }

    // useProxy false: no proxy at all, whatever the system's settings or proxy (which is then never consulted); true:
    // proxy, or the system's when it is null. Internal for the tests of its configuration.
    internal static SocketsHttpHandler CreateHandler(bool useProxy, IWebProxy? proxy) => new()
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        PreAuthenticate = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),

        // A response the client abandons (over MaxResponseBytes, an error status, a token answer it refuses) closes its
        // connection instead of reading up to 1 MiB more of it to reuse the connection.
        MaxResponseDrainSize = 0,

        // No DistributedContextPropagator: SocketsHttpHandler then leaves its DiagnosticsHandler out of the chain, so the
        // client sends no trace headers to the source, starts no System.Net.Http activity (whose url.full would carry a
        // Patient id) and raises no HttpHandlerDiagnosticListener event (whose payload is the request, credentials and all).
        ActivityHeadersPropagator = null,
        UseProxy = useProxy,
        Proxy = proxy,
    };

    private static FhirSourceRead SourceRead(Exchange exchange) => exchange.Failure switch
    {
        Failure.Redirect => new FhirSourceRead.Failed(Redirected),
        Failure.TooLarge => new FhirSourceRead.TooLarge(),
        Failure.TimedOut => new FhirSourceRead.Failed(TimedOut),
        Failure.Unreachable => new FhirSourceRead.Failed(Unreachable),
        _ => exchange.Status switch
        {
            HttpStatusCode.NotFound => new FhirSourceRead.NotFound(),
            HttpStatusCode.Gone => new FhirSourceRead.Gone(),
            _ when exchange.Body is { } body => new FhirSourceRead.Succeeded(body),
            _ => new FhirSourceRead.Failed(UnexpectedStatus((int)exchange.Status)),
        },
    };

    private static IEnumerable<KeyValuePair<string, string>> TokenForm(FhirSyncAuth auth)
    {
        yield return new("grant_type", "client_credentials");
        yield return new("client_id", auth.ClientId!);
        yield return new("client_secret", auth.ClientSecret!);
        if (auth.Scope is { } scope)
        {
            yield return new("scope", scope);
        }
    }

    // The token is only ever placed in an Authorization header, so it must be a b64token (no white space or line break);
    // token_type is required by RFC 6749 §5.1 and must be Bearer, the only kind this client can present.
    private static bool TryReadToken(ReadOnlyMemory<byte> body, out string accessToken, out int? expiresIn)
    {
        accessToken = string.Empty;
        expiresIn = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, TokenJsonOptions);
        }
        catch (JsonException)
        {
            // An unreadable token response is the endpoint's failure, reported by the caller with a fixed sentence.
            return false;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGetString(root, "access_token", out string? token)
                || !FhirSyncOptionsValidator.IsB64Token(token)
                || !TryGetString(root, "token_type", out string? type)
                || !string.Equals(type, BearerScheme, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (root.TryGetProperty("expires_in", out JsonElement expiry))
            {
                if (!TryReadSeconds(expiry, out int seconds))
                {
                    return false;
                }

                expiresIn = seconds;
            }

            accessToken = token;
            return true;
        }
    }

    private static bool TryGetString(JsonElement element, string name, [NotNullWhen(true)] out string? value)
    {
        value = element.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.String
            ? Decode(property)
            : null;
        return value is not null;
    }

    // A JSON string, or null when it cannot be decoded: JSON's grammar allows an escaped unpaired surrogate ("\ud800"),
    // which a .NET string cannot hold, and GetString throws for it (its only failure on a string). The token response is
    // then unusable like any other malformed one (TokenNotIssued); the exception's text is not kept.
    private static string? Decode(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // RFC 6749 makes expires_in a number of seconds; some servers send it as a string of digits.
    private static bool TryReadSeconds(JsonElement expiry, out int seconds)
    {
        seconds = 0;
        return expiry.ValueKind switch
        {
            JsonValueKind.Number => expiry.TryGetInt32(out seconds),
            JsonValueKind.String => int.TryParse(Decode(expiry), NumberStyles.None, CultureInfo.InvariantCulture, out seconds),
            _ => false,
        };
    }

    // Reads the body as a stream and gives up (null) as soon as it would exceed maxBytes; disposing the response then
    // closes the connection instead of draining it.
    private static async Task<byte[]?> ReadBoundedAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > maxBytes)
        {
            return null;
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = new ArrayBufferWriter<byte>();
            while (true)
            {
                int read = await stream.ReadAsync(buffer.GetMemory(ReadChunkBytes)[..ReadChunkBytes], cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return buffer.WrittenSpan.ToArray();
                }

                if (buffer.WrittenCount + (long)read > maxBytes)
                {
                    return null;
                }

                buffer.Advance(read);
            }
        }
    }

    private async Task<Attempt> GetOnceAsync(FhirSyncTenant tenant, Uri requestUri, bool renewToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(FhirJson));
        switch (tenant.Auth.Mode)
        {
            case FhirSyncAuthMode.Bearer:
                request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, tenant.Auth.BearerToken);
                break;
            case FhirSyncAuthMode.ClientCredentials:
                TokenOutcome token = await GetTokenAsync(tenant, renewToken, cancellationToken).ConfigureAwait(false);
                if (token.Failure is { } failure)
                {
                    return new Attempt(new FhirSourceRead.Failed(failure));
                }

                request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, token.AccessToken);
                break;
        }

        Exchange exchange = await SendAsync(request, tenant.RequestTimeout, tenant.MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        return exchange is { Failure: Failure.None, Status: HttpStatusCode.Unauthorized }
            ? new Attempt(null)
            : new Attempt(SourceRead(exchange));
    }

    private async Task<TokenOutcome> GetTokenAsync(FhirSyncTenant tenant, bool renew, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (!renew && _tokens.TryGetValue(tenant.TenantId, out CachedToken? cached) && now < cached.RenewAt)
        {
            return new TokenOutcome(cached.AccessToken, null);
        }

        _tokens.TryRemove(tenant.TenantId, out _);
        using var request = new HttpRequestMessage(HttpMethod.Post, tenant.Auth.TokenEndpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(Json));
        request.Content = new FormUrlEncodedContent(TokenForm(tenant.Auth));
        Exchange exchange = await SendAsync(request, tenant.RequestTimeout, MaxTokenResponseBytes, cancellationToken).ConfigureAwait(false);
        switch (exchange.Failure)
        {
            case Failure.TimedOut:
                return new TokenOutcome(null, TokenTimedOut);
            case Failure.Unreachable:
                return new TokenOutcome(null, TokenUnreachable);
            case Failure.None when exchange.Body is { } body && TryReadToken(body, out string token, out int? expiresIn):
                // Renewed a minute early, timed from before the request, so a cached token never reaches the source expired.
                if (expiresIn is { } seconds && TimeSpan.FromSeconds(seconds) > TokenRenewalMargin)
                {
                    _tokens[tenant.TenantId] = new CachedToken(token, now + TimeSpan.FromSeconds(seconds) - TokenRenewalMargin);
                }

                return new TokenOutcome(token, null);
            default:
                return new TokenOutcome(null, TokenNotIssued);
        }
    }

    // One request with its own timeout: a success body is read within maxBytes; any other answer's body is not read. The
    // caller's cancellation is thrown; the timeout, a redirect, an oversize body and a network failure are returned.
    private async Task<Exchange> SendAsync(HttpRequestMessage request, TimeSpan timeout, int maxBytes, CancellationToken cancellationToken)
    {
        using var timer = new CancellationTokenSource(timeout, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        try
        {
            // Only https may go through a proxy; anything else (the settings allow plaintext for loopback only) goes direct.
            HttpClient http = request.RequestUri!.Scheme == Uri.UriSchemeHttps ? _https : _plaintext;
            using HttpResponseMessage response = await http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token)
                .ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                return new Exchange(response.StatusCode, null, Failure.Redirect);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new Exchange(response.StatusCode, null, Failure.None);
            }

            byte[]? body = await ReadBoundedAsync(response.Content, maxBytes, linked.Token).ConfigureAwait(false);
            return new Exchange(response.StatusCode, body, body is null ? Failure.TooLarge : Failure.None);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Only the timer can have canceled: the HttpClient's own timeout is infinite.
            return new Exchange(default, null, Failure.TimedOut);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            // The exception's message can name the host or URL, so only the fixed failure is kept.
            return new Exchange(default, null, Failure.Unreachable);
        }
    }

    /// <summary>One request's answer: its status, the success body, or why there is none.</summary>
    private readonly record struct Exchange(HttpStatusCode Status, byte[]? Body, Failure Failure);

    /// <summary>One GET: the read, or null when the source refused the credentials (401).</summary>
    private readonly record struct Attempt(FhirSourceRead? Read)
    {
        public bool Unauthorized => Read is null;
    }

    /// <summary>A token, or the fixed sentence of why there is none. Not a record, so no generated ToString prints the token.</summary>
    private readonly struct TokenOutcome(string? accessToken, string? failure)
    {
        public string? AccessToken { get; } = accessToken;

        public string? Failure { get; } = failure;
    }

    /// <summary>A cached token and when it must be renewed. Not a record, so no generated ToString prints the token.</summary>
    private sealed class CachedToken(string accessToken, DateTimeOffset renewAt)
    {
        public string AccessToken { get; } = accessToken;

        public DateTimeOffset RenewAt { get; } = renewAt;
    }
}
