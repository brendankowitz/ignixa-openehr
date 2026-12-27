// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Autofac;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

public sealed class PurgeKeyRotationTests
{
    internal const string NewKeyId = "test:purge-v2";
    internal const string SourcePurged = "The FHIR source was physically deleted from this server and is not ingested again.";
    private const string Observation = """
        {"resourceType":"Observation","id":"bp","meta":{"versionId":"2"},"status":"final",
         "code":{"coding":[{"system":"http://loinc.org","code":"85354-9"}]},
         "subject":{"reference":"Patient/p1"},"effectiveDateTime":"2024-05-01T09:30:00+02:00",
         "component":[
          {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"value":125,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}},
          {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4"}]},"valueQuantity":{"value":85,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}]}
        """;

    [Fact]
    public async Task GivenAnIngestedSourcePurgedBeforeRotation_WhenItIsResubmitted_ThenTheOldDigestMatchesOrIngestionFailsClosed()
    {
        using var bootstrap = new BootstrapFolder();
        bootstrap.CopyBloodPressure(1);
        var keys = new RestartKeyProvider();
        var store = new InMemoryOpenEhrStore(new HmacSourceKeyDigester(keys), TimeProvider.System);
        var tenant = new TenantId(1);
        string token = ClientTokens.AttributableTenantAdmin(1);
        PurgeTarget target;

        await using (WebFactory original = Start(ClientHosts.MultiTenantJwtWithPurgeKey()))
        {
            using HttpClient http = original.CreateClient();
            OpenEhrClient admin = ClientHosts.TenantClient(http, original, tenantId: 1, token);
            using HttpResponseMessage created = await CommitAsync(http, token);
            created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
            string[] location = created.Headers.Location!.OriginalString.Split('/');
            string ehrId = location[^3];
            string compositionId = ClientFixtures.ObjectIdOf(location[^1]);
            target = PurgeTarget.Composition(Guid.Parse(ehrId), Guid.Parse(compositionId));

            (await admin.PurgeCompositionAsync(ehrId, compositionId)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            PurgeTombstone tombstone = (await store.GetTombstoneAsync(tenant, target, CancellationToken.None)).ShouldNotBeNull();
            tombstone.SourceKeys.ShouldHaveSingleItem().KeyId.ShouldBe(ClientHosts.PurgeKeyId);
        }

        await using (WebFactory rotated = Start(Rotated(ClientHosts.MultiTenantJwtWithPurgeKey(), "1")))
        {
            using HttpClient http = rotated.CreateClient();
            keys.GetCurrentKey(tenant)?.KeyId.ShouldBe(NewKeyId);
            using HttpResponseMessage refused = await CommitAsync(http, token);
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await refused.Content.ReadAsStringAsync()).ShouldContain(SourcePurged);
        }

        await using (WebFactory missing = Start(Rotated(ClientHosts.MultiTenantJwt(), "0")))
        {
            using HttpClient http = missing.CreateClient();
            using HttpResponseMessage refused = await CommitAsync(http, token);
            refused.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
            missing.Logs.Entries.ShouldContain(entry => entry.State.Any(pair =>
                pair.Key == "ExceptionTypes" && pair.Value!.Contains(nameof(PurgeKeyUnavailableException), StringComparison.Ordinal)));
            (await store.GetTombstoneAsync(tenant, target, CancellationToken.None)).ShouldNotBeNull();
        }

        // Only the InMemory store survives the simulated restart. Its real HMAC digester reads from each new host's
        // startup snapshot through this test-only seam; purge, tombstone lookup and ingestion are not substituted.
        WebFactory Start(WebFactory factory) => bootstrap.ConfigureFhirIntegration(factory, withBootstrapPath: true, 1)
            .WithContainer(builder => builder.Register(context =>
            {
                keys.Current = context.Resolve<IPurgeKeyProvider>();
                return store;
            }).AsImplementedInterfaces().SingleInstance());
    }

    internal static WebFactory Rotated(WebFactory factory, string index) => factory
        .WithAppSetting("OpenEhr:PurgeKeys:CurrentKeyId", NewKeyId)
        .WithAppSetting($"OpenEhr:PurgeKeys:Keys:{index}:Id", NewKeyId)
        .WithAppSetting($"OpenEhr:PurgeKeys:Keys:{index}:Material", Convert.ToBase64String(Encoding.UTF8.GetBytes(
            "q47-rotated-printable-test-marker-not-a-production-key")));

    internal static async Task<HttpResponseMessage> CommitAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/tenant/1/fhir-connect/$commit?templateId=Blood%20Pressure");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(Observation, Encoding.UTF8, "application/fhir+json");
        return await client.SendAsync(request);
    }

    private sealed class RestartKeyProvider : IPurgeKeyProvider
    {
        public IPurgeKeyProvider Current { get; set; } = NoPurgeKeys.Instance;

        public PurgeKey? GetCurrentKey(TenantId tenantId) => Current.GetCurrentKey(tenantId);

        public PurgeKey? FindKey(TenantId tenantId, string keyId) => Current.FindKey(tenantId, keyId);
    }
}
