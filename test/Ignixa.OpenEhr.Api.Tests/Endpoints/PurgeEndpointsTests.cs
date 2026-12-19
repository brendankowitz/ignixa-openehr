// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Autofac;
using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application.Admin;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class PurgeEndpointsTests
{
    private const string AdminPath = "/tenant/1/admin/ehr";
    private const string EhrPath = "/tenant/1/openehr/v1/ehr";
    private const string EhrId = "54900d94-cd94-42a4-ad7f-f7d41b07102f";
    private const string CompositionUid = "35E60A27-1A59-4D0A-9693-EAA3AACD7474";
    private const string AdminRole = "openehr.admin";
    private const string ObjectId = "actor-object";
    private const string Subject = "actor-subject";
    private const string KeyFailureDetail = "test retained key details";

    [Fact]
    public async Task GivenTheWebHost_WhenEnumeratingPhysicalDeleteRoutes_ThenOnlyThreeTenantAdminDeletesExist()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        RouteEndpoint[] endpoints = factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText!.Contains("/admin/ehr", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        const string pattern = "/tenant/{tenantId:openEhrTenantId}/admin/ehr";
        endpoints.Select(endpoint => $"{endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single()} {endpoint.RoutePattern.RawText}")
            .ShouldBe([$"DELETE {pattern}/{{ehr_id}}", $"DELETE {pattern}/{{ehr_id}}/composition/{{uid}}", $"DELETE {pattern}/all"], ignoreOrder: true);
        foreach (RouteEndpoint endpoint in endpoints)
        {
            endpoint.Metadata.GetMetadata<OpenEhrTenantScopeMetadata>().ShouldNotBeNull().RouteQualified.ShouldBeTrue();
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy);
            policies.ShouldContain(OpenEhrAuthorizationPolicies.TenantAccess);
            policies.ShouldContain(OpenEhrAuthorizationPolicies.Admin);
            endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(false, null, null, null, 401)]
    [InlineData(false, "1", "reader", ObjectId, 403)]
    [InlineData(false, "2", AdminRole, ObjectId, 403)]
    [InlineData(false, "1", AdminRole, null, 403)]
    [InlineData(false, "1", AdminRole, " \t", 403)]
    [InlineData(true, null, null, null, 403)]
    public async Task GivenAnUnattributableOrUnauthorizedCaller_WhenDeleting_ThenNeitherCommandIsSent(
        bool localDemo, string? tenant, string? role, string? oid, int status)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Record(localDemo ? OpenEhrFactory.LocalDemo() : OpenEhrFactory.MultiTenantJwt(), requests);
        using HttpClient client = factory.CreateClient();
        if (tenant is not null)
        {
            Authenticate(client, tenant, role!, oid, sub: null);
        }

        using HttpResponseMessage ehr = await client.DeleteAsync($"{AdminPath}/{EhrId}?actor=request-actor");
        using HttpResponseMessage composition = await client.DeleteAsync($"{AdminPath}/{EhrId}/composition/{CompositionUid}");

        await ehr.ShouldBeOpenEhrErrorAsync(status);
        await composition.ShouldBeOpenEhrErrorAsync(status);
        Purges(requests).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, ObjectId, Subject, "", ObjectId, PurgeReason.GdprErasure)]
    [InlineData(true, null, Subject, "?reason=AdministrativeCorrection", Subject, PurgeReason.AdministrativeCorrection)]
    [InlineData(true, " ", Subject, "?reason=GdprErasure", Subject, PurgeReason.GdprErasure)]
    public async Task GivenATenantAdmin_WhenDeleting_ThenTheCommandUsesTheResolvedTenantStableActorAndReason(
        bool composition, string? oid, string sub, string query, string actor, PurgeReason reason)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Record(OpenEhrFactory.MultiTenantJwt(), requests);
        using HttpClient client = factory.CreateClient();
        Authenticate(client, "2", AdminRole, oid, sub);
        string target = composition ? $"{EhrId}/composition/{CompositionUid}" : EhrId;

        using HttpResponseMessage response = await client.DeleteAsync($"/tenant/2/admin/ehr/{target}{query}");

        (await response.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("This server is not configured to tombstone purged data.");
        var tenant = new TenantId(2);
        object expected = composition
            ? new PurgeCompositionCommand(tenant, Guid.Parse(EhrId), CompositionUid, actor, reason)
            : new PurgeEhrCommand(tenant, Guid.Parse(EhrId), actor, reason);
        Purges(requests).ShouldHaveSingleItem().ShouldBe(expected);
    }

    [Theory]
    [InlineData("?reason=")]
    [InlineData("?reason=1")]
    [InlineData("?reason=gdprerasure")]
    [InlineData("?reason=GdprErasure&reason=GdprErasure")]
    public async Task GivenAnInvalidReason_WhenDeleting_Then400WithoutDispatch(string query)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Record(OpenEhrFactory.SingleTenantJwt(), requests);
        using HttpClient client = factory.CreateClient();
        Authenticate(client);

        using HttpResponseMessage ehr = await client.DeleteAsync($"{AdminPath}/{EhrId}{query}");
        using HttpResponseMessage composition = await client.DeleteAsync($"{AdminPath}/{EhrId}/composition/{CompositionUid}{query}");

        string message = await ehr.ShouldBeOpenEhrErrorAsync(400);
        message.ShouldBe("The purge reason is not valid.");
        (await composition.ShouldBeOpenEhrErrorAsync(400)).ShouldBe(message);
        Purges(requests).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData("reader", 403)]
    [InlineData(AdminRole, 405)]
    public async Task GivenTheBulkRoute_WhenDeleting_ThenItIsGuardedAndNeverDispatches(string? role, int status)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Record(OpenEhrFactory.SingleTenantJwt(), requests);
        using HttpClient client = factory.CreateClient();
        if (role is not null)
        {
            Authenticate(client, role: role);
        }

        using HttpResponseMessage response = await client.DeleteAsync($"{AdminPath}/all?ehr_id={EhrId}&reason=");

        await response.ShouldBeOpenEhrErrorAsync(status);
        if (status == 405)
        {
            response.Content.Headers.GetValues("Allow").ShouldBe([""]);
        }

        Purges(requests).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANameOnlyLocalDemoAdmin_WhenDeletingAll_Then403WithoutAllowOrDispatch()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Record(OpenEhrFactory.LocalDemo(), requests);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.DeleteAsync($"{AdminPath}/all");

        await response.ShouldBeOpenEhrErrorAsync(403);
        response.Content.Headers.Contains("Allow").ShouldBeFalse();
        Purges(requests).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAReadableEhrAndATestKey_WhenPurgedAndRepeated_Then204AndTheEhrIsNoLongerReadable()
    {
        await using OpenEhrFactory factory = WithKey(OpenEhrFactory.SingleTenantJwt());
        using HttpClient client = factory.CreateClient();
        Authenticate(client);
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, EhrPath);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        string id = created.ETagUid();
        using HttpResponseMessage before = await client.GetAsync($"{EhrPath}/{id}");
        before.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{AdminPath}/{id}")
        {
            Content = new StringContent("ignored body"),
        };
        request.Headers.Accept.ParseAdd("text/plain");
        using HttpResponseMessage purged = await client.SendAsync(request);

        purged.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await purged.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        using HttpResponseMessage after = await client.GetAsync($"{EhrPath}/{id}");
        await after.ShouldBeOpenEhrErrorAsync(404);

        using HttpResponseMessage repeated = await client.DeleteAsync($"{AdminPath}/{id}");
        repeated.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await repeated.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnUnknownEhr_WhenPurgedWithAKey_Then404WithoutTheIdentifier()
    {
        await using OpenEhrFactory factory = WithKey(OpenEhrFactory.SingleTenantJwt());
        using HttpClient client = factory.CreateClient();
        Authenticate(client);

        using HttpResponseMessage response = await client.DeleteAsync($"{AdminPath}/{EhrId}");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR was not found.");
        (await response.Content.ReadAsStringAsync()).ShouldNotContain(EhrId);
    }

    [Fact]
    public async Task GivenAMalformedCompositionUid_WhenPurgedWithAKey_ThenTheHandlerRejectsTheUid()
    {
        await using OpenEhrFactory factory = WithKey(OpenEhrFactory.SingleTenantJwt());
        using HttpClient client = factory.CreateClient();
        Authenticate(client);

        using HttpResponseMessage response = await client.DeleteAsync($"{AdminPath}/{EhrId}/composition/not-a-uuid");

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["versioned_object_uid is not a valid UUID."]);
    }

    [Fact]
    public async Task GivenAPurgeAboveTheSynchronousLimit_WhenDeleted_Then409AndTheEhrRemainsReadable()
    {
        await using OpenEhrFactory factory = WithKey(OpenEhrFactory.SingleTenantJwt())
            .WithContainer(builder => builder.RegisterInstance(new PhysicalDeleteOptions { MaxRowsPerPurge = 1 }));
        using HttpClient client = factory.CreateClient();
        Authenticate(client);
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, EhrPath);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        string id = created.ETagUid();

        using HttpResponseMessage response = await client.DeleteAsync($"{AdminPath}/{id}");
        using HttpResponseMessage after = await client.GetAsync($"{EhrPath}/{id}");

        (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The purge exceeds this server's synchronous limit.");
        after.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenAKeyWithdrawnDuringStorePurge_WhenDeleting_Then501WithoutExceptionDetails()
    {
        IPurgeKeyProvider keys = Substitute.For<IPurgeKeyProvider>();
        var key = new PurgeKey("test-key", "q10e test-only purge key material"u8);
        keys.GetCurrentKey(new TenantId(1)).Returns(_ => key, _ => throw new PurgeKeyUnavailableException(KeyFailureDetail));
        await using OpenEhrFactory factory = OpenEhrFactory.SingleTenantJwt()
            .WithContainer(builder => builder.RegisterInstance(keys));
        using HttpClient client = factory.CreateClient();
        Authenticate(client);

        using HttpResponseMessage response = await client.DeleteAsync($"{AdminPath}/{EhrId}");

        (await response.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("This server is not configured to tombstone purged data.");
        (await response.Content.ReadAsStringAsync()).ShouldNotContain(KeyFailureDetail);
        keys.Received(2).GetCurrentKey(new TenantId(1));
    }

    [Fact]
    public async Task GivenAnEscapedPurgeKeyException_WhenDeleting_Then500WithoutExceptionDetails()
    {
        IPurgeKeyProvider keys = Substitute.For<IPurgeKeyProvider>();
        keys.GetCurrentKey(new TenantId(1)).Throws(new PurgeKeyUnavailableException(KeyFailureDetail));
        await using OpenEhrFactory factory = OpenEhrFactory.SingleTenantJwt()
            .WithContainer(builder => builder.RegisterInstance(keys));
        using HttpClient client = factory.CreateClient();
        Authenticate(client);

        using HttpResponseMessage response = await client.DeleteAsync($"{AdminPath}/{EhrId}");

        (await response.ShouldBeOpenEhrErrorAsync(500)).ShouldStartWith("An unexpected error occurred. Trace id: ");
        string body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain(KeyFailureDetail);
        body.ShouldNotContain(nameof(PurgeKeyUnavailableException));
        body.ShouldNotContain(EhrId);
    }

    private static OpenEhrFactory Record(OpenEhrFactory factory, ConcurrentQueue<object> requests) =>
        factory.WithContainer(builder => RecordingMediator.Register(builder, requests));

    private static IEnumerable<object> Purges(ConcurrentQueue<object> requests) =>
        requests.Where(request => request is PurgeEhrCommand or PurgeCompositionCommand);

    private static OpenEhrFactory WithKey(OpenEhrFactory factory)
    {
        IPurgeKeyProvider keys = Substitute.For<IPurgeKeyProvider>();
        var tenant = new TenantId(1);
        var key = new PurgeKey("test-key", "q10e test-only purge key material"u8);
        keys.GetCurrentKey(tenant).Returns(key);
        keys.FindKey(tenant, "test-key").Returns(key);
        return factory.WithContainer(builder => builder.RegisterInstance(keys));
    }

    private static void Authenticate(HttpClient client, string tenant = "1", string role = AdminRole, string? oid = ObjectId, string? sub = null)
    {
        List<Claim> claims = [TestTokens.Claim("tenant_id", tenant), TestTokens.Claim("roles", role), TestTokens.Claim("name", "Display Name")];
        if (oid is not null)
        {
            claims.Add(TestTokens.Claim("oid", oid));
        }

        if (sub is not null)
        {
            claims.Add(TestTokens.Claim("sub", sub));
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Valid([.. claims]));
    }
}
