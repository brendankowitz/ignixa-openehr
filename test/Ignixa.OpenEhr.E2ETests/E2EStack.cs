// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>The running stack as the tests see it: one shared transport, a client per tenant and the shared setup.</summary>
internal static class E2EStack
{
    public const int TenantOne = 1;
    public const int TenantTwo = 2;

    /// <summary>
    /// How long one FHIR scenario may take in all, its bounded polls (<see cref="E2EPoll.SyncBound"/> each) included. The
    /// longest scenarios poll three times in a row, so this is longer than three bounds and the poll's own timeout, which
    /// names what was awaited, fires before the scenario's. xUnit 2 gives a test no cancellation token, so each scenario
    /// makes its own with <see cref="StartScenarioTimeout"/>.
    /// </summary>
    public static readonly TimeSpan ScenarioBound = TimeSpan.FromMinutes(5);

    /// <summary>The one transport every E2E request uses (<see cref="CreateHttpClient"/>), to the openEHR stack and the FHIR server alike.</summary>
    internal static HttpClient Http { get; } = CreateHttpClient();

    // Templates are per tenant and a second upload of an id is 409. Each run has its own template id, so the upload
    // happens once per run, to tenant 1 only, and a 409 would be a real failure. Tenant 2 never gets it, which keeps
    // "tenant 1's template is not visible to tenant 2" true whatever the order of the tests or what else uploads.
    private static readonly Lazy<Task> TemplateReady = new(() => Client(TenantOne).UploadTemplateAsync(E2EData.TemplateXml()));

    public static OpenEhrClient Client(int tenantId) => new(Http, OpenEhrServiceAddress.ForTenant(E2EEnvironment.RequireHealthyBaseUri(), tenantId));

    /// <summary>
    /// Builds the transport every E2E request uses (the SDK clients and raw requests alike). It ignores the system proxy
    /// and does not follow redirects, as the health probe does, so the probe and the tests take the same route to the
    /// stack and a redirect cannot move a test's request away from the address it named.
    /// </summary>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The HttpClient owns the handler and disposes it with itself.")]
    internal static HttpClient CreateHttpClient() => new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>A token source canceled after <see cref="ScenarioBound"/>: the token a scenario passes to every request, helper and poll.</summary>
    public static CancellationTokenSource StartScenarioTimeout() => new(ScenarioBound);

    /// <summary>Uploads this run's template (<see cref="E2EData.TemplateId"/>) to tenant 1 on first use.</summary>
    public static Task EnsureTemplateAsync() => TemplateReady.Value;

    /// <summary>A raw GET of <paramref name="pathAfterRoot"/> (no leading slash), for routes the client refuses to build.</summary>
    public static Task<HttpResponseMessage> GetRawAsync(string pathAfterRoot) => GetRawAsync(pathAfterRoot, CancellationToken.None);

    /// <summary>A raw GET of <paramref name="pathAfterRoot"/> (no leading slash), for routes the client refuses to build.</summary>
    public static Task<HttpResponseMessage> GetRawAsync(string pathAfterRoot, CancellationToken cancellationToken)
        => Http.GetAsync(RawUri(pathAfterRoot), cancellationToken);

    /// <summary>A raw POST of <paramref name="content"/> (none when null) to <paramref name="pathAfterRoot"/> (no leading slash), for routes the client has no method for.</summary>
    public static Task<HttpResponseMessage> PostRawAsync(string pathAfterRoot, HttpContent? content, CancellationToken cancellationToken)
        => Http.PostAsync(RawUri(pathAfterRoot), content, cancellationToken);

    /// <summary>Creates an EHR with a server-assigned id and returns the id.</summary>
    public static async Task<string> CreateEhrAsync(int tenantId = TenantOne)
    {
        OpenEhrWriteResponse<Ehr> created = await Client(tenantId).CreateEhrAsync();
        return created.ETag.ShouldNotBeNull();
    }

    /// <summary>Commits a new composition from the vendored fixture and returns its version uid.</summary>
    public static async Task<string> CreateCompositionAsync(string ehrId, Composition? composition = null)
    {
        await EnsureTemplateAsync();
        OpenEhrWriteResponse<Composition> created = await Client(TenantOne).CreateCompositionAsync(ehrId, composition ?? E2EData.NewComposition());
        return created.ETag.ShouldNotBeNull();
    }

    /// <summary>The absolute address of <paramref name="pathAfterRoot"/> (no leading slash) on the openEHR stack, for raw requests that need their own headers.</summary>
    public static Uri RawUri(string pathAfterRoot) => new(E2EEnvironment.RequireHealthyBaseUri().AbsoluteUri.TrimEnd('/') + "/" + pathAfterRoot);
}
