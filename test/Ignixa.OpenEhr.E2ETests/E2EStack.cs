// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>The running stack as the tests see it: one shared transport, a client per tenant and the shared setup.</summary>
internal static class E2EStack
{
    public const int TenantOne = 1;
    public const int TenantTwo = 2;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    // Templates are per tenant and a second upload of an id is 409, so the template goes up once per run, to tenant 1
    // only. A run against a volume that already has it treats 409 as success. Tenant 2 never gets it, which keeps
    // "tenant 1's template is not visible to tenant 2" true on every run, whatever the order of the tests.
    private static readonly Lazy<Task> TemplateReady = new(UploadTemplateAsync);

    public static OpenEhrClient Client(int tenantId) => new(Http, OpenEhrServiceAddress.ForTenant(E2EEnvironment.BaseUri, tenantId));

    /// <summary>Makes sure template <see cref="E2EData.TemplateId"/> exists in tenant 1.</summary>
    public static Task EnsureTemplateAsync() => TemplateReady.Value;

    /// <summary>A raw GET of <paramref name="pathAfterRoot"/> (no leading slash), for routes the client refuses to build.</summary>
    public static Task<HttpResponseMessage> GetRawAsync(string pathAfterRoot)
        => Http.GetAsync(new Uri(E2EEnvironment.BaseUri.AbsoluteUri.TrimEnd('/') + "/" + pathAfterRoot));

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

    private static async Task UploadTemplateAsync()
    {
        try
        {
            await Client(TenantOne).UploadTemplateAsync(E2EData.TemplateXml());
        }
        catch (OpenEhrApiException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            // Already uploaded by an earlier run against this volume.
        }
    }
}
