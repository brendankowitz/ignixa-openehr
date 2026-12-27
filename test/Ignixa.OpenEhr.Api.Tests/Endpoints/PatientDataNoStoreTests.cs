// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Ehrs;
using Medino;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// Patient data answers, successful or not, carry exactly one <c>Cache-Control: no-store</c> over HTTP and keep their
/// version headers. <c>TenantRouteGroupGuardTests</c> pins the endpoint metadata behind it.
/// </summary>
public sealed class PatientDataNoStoreTests
{
    private const string Base = SingleTenantBase;
    private const string UnknownId = "54900d94-cd94-42a4-ad7f-f7d41b07102f";
    private const string Folder = """
        {"_type":"FOLDER","archetype_node_id":"at0000","name":{"_type":"DV_TEXT","value":"root"}}
        """;

    [Fact]
    public async Task GivenAnEhr_WhenItsRecordsAreWrittenAndRead_ThenEveryAnswerIsNoStoreAndKeepsItsVersionHeaders()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();

        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr", null, Header("Prefer", "return=identifier"));
        using JsonDocument ehr = await created.ReadJsonAsync();
        string ehrPath = $"{Base}/ehr/{ehr.RootElement.GetProperty("uid").GetString()}";
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, ehrPath);
        using HttpResponseMessage status = await client.SendJsonAsync(HttpMethod.Get, $"{ehrPath}/ehr_status");
        using HttpResponseMessage composed = await client.SendJsonAsync(HttpMethod.Post, $"{ehrPath}/composition", Compositions.Evaluation);
        string versionUid = composed.ETagUid();
        using HttpResponseMessage composition = await client.SendJsonAsync(HttpMethod.Get, $"{ehrPath}/composition/{versionUid}");
        using HttpResponseMessage stale = await client.SendJsonAsync(
            HttpMethod.Put, $"{ehrPath}/composition/{ObjectIdOf(versionUid)}", Compositions.Evaluation, Header("If-Match", $"\"{UnknownId}::x::1\""));
        using HttpResponseMessage contributed = await client.SendJsonAsync(
            HttpMethod.Post, $"{ehrPath}/contribution", Contributions.Body([Contributions.Create(Compositions.Evaluation)]));
        using HttpResponseMessage contribution = await client.SendJsonAsync(HttpMethod.Get, $"{ehrPath}/contribution/{contributed.ETagUid()}");
        using HttpResponseMessage directoryCreated = await client.SendJsonAsync(HttpMethod.Post, $"{ehrPath}/directory", Folder);
        using HttpResponseMessage directory = await client.SendJsonAsync(HttpMethod.Get, $"{ehrPath}/directory");
        using HttpResponseMessage tags = await client.SendJsonAsync(HttpMethod.Get, $"{ehrPath}/tags");

        ShouldBeNoStore(created, HttpStatusCode.Created);
        ShouldBeNoStore(read, HttpStatusCode.OK);
        ShouldBeNoStore(status, HttpStatusCode.OK);
        ShouldBeNoStore(composed, HttpStatusCode.Created);
        ShouldBeNoStore(composition, HttpStatusCode.OK);
        ShouldBeNoStore(stale, HttpStatusCode.PreconditionFailed);
        ShouldBeNoStore(contributed, HttpStatusCode.Created);
        ShouldBeNoStore(contribution, HttpStatusCode.OK);
        ShouldBeNoStore(directoryCreated, HttpStatusCode.Created);
        ShouldBeNoStore(directory, HttpStatusCode.OK);
        ShouldBeNoStore(tags, HttpStatusCode.OK);
        foreach (HttpResponseMessage versioned in new[] { status, composition, directory })
        {
            versioned.ETagUid().ShouldNotBeNullOrEmpty();
            versioned.Content.Headers.LastModified.ShouldNotBeNull();
        }

        stale.ETagUid().ShouldBe(versionUid);
    }

    [Theory]
    [InlineData("GET", $"{Base}/ehr/{UnknownId}", null, "application/json", 404)]
    [InlineData("GET", $"{Base}/ehr/{UnknownId}", null, "text/plain", 406)]
    [InlineData("POST", $"{Base}/ehr", "text/plain", "application/json", 415)]
    [InlineData("GET", $"{Base}/ehr/{UnknownId}/composition/{UnknownId}", null, "application/json", 404)]
    [InlineData("GET", $"{Base}/ehr/{UnknownId}/contribution/{UnknownId}", null, "application/json", 404)]
    [InlineData("GET", $"/tenant/1/openehr/v1/ehr/{UnknownId}/tags", null, "application/json", 404)]
    [InlineData("POST", "/tenant/1/fhir-connect/$tofhir", "application/fhir+json", "application/fhir+json", 400)]
    public async Task GivenAFailingPatientDataRequest_WhenAnswered_ThenItIsNoStore(
        string method, string uri, string? contentType, string accept, int status)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), uri);
        if (contentType is not null)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, contentType);
        }

        request.Headers.TryAddWithoutValidation("Accept", accept);

        using HttpResponseMessage response = await client.SendAsync(request);

        ShouldBeNoStore(response, (HttpStatusCode)status);
    }

    [Theory]
    [InlineData("GET", $"/tenant/1/openehr/v1/ehr/{UnknownId}", null, null, 401)]
    [InlineData("GET", $"/tenant/1/openehr/v1/ehr/{UnknownId}", "2", null, 403)]
    [InlineData("DELETE", "/tenant/1/admin/ehr/all", null, null, 401)]
    [InlineData("DELETE", "/tenant/1/admin/ehr/all", "1", "openehr.admin", 405)]
    [InlineData("DELETE", $"/tenant/1/admin/ehr/{UnknownId}?reason=none", "1", "openehr.admin", 400)]
    [InlineData("DELETE", $"/tenant/1/admin/ehr/{UnknownId}", "1", "openehr.admin", 501)]
    public async Task GivenAnAuthenticatedOrAnonymousCaller_WhenAnswered_ThenItIsNoStore(
        string method, string uri, string? tenant, string? role, int status)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt();
        using HttpClient client = factory.CreateClient();
        (string Name, string Value)[] headers = tenant is null
            ? []
            : [Bearer(TestTokens.Valid(
                TestTokens.Claim("tenant_id", tenant), TestTokens.Claim("oid", "actor"), TestTokens.Claim("roles", role ?? "reader")))];

        using HttpResponseMessage response = await client.SendJsonAsync(new HttpMethod(method), uri, null, headers);

        ShouldBeNoStore(response, (HttpStatusCode)status);
    }

    // The exception middleware clears the failed response's headers before writing the 500.
    [Fact]
    public async Task GivenAnUnhandledFailure_WhenAnEhrIsRead_ThenThe500IsNoStore()
    {
        IMediator mediator = Substitute.For<IMediator>();
        mediator.SendAsync(Arg.Any<IRequest<OpenEhrResult<EhrView>>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("failure"));
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => builder.RegisterInstance(mediator).As<IMediator>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{UnknownId}");

        ShouldBeNoStore(response, HttpStatusCode.InternalServerError);
    }

    private static void ShouldBeNoStore(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        response.Headers.TryGetValues("Cache-Control", out IEnumerable<string>? values).ShouldBeTrue($"{response.RequestMessage!.RequestUri}");
        values.ShouldBe(["no-store"]);
    }
}
