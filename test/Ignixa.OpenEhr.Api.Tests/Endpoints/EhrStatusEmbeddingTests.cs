// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Net;
using System.Text.Json;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>OpenEhr:Api:Compatibility:EmbedEhrStatusInEhr</c>: off, the EHR resource's <c>ehr_status</c> is the spec's OBJECT_REF;
/// on, it is the current EHR_STATUS itself (EHRbase's shape, which the openEHR CNF Robot keywords read).
/// </summary>
public sealed class EhrStatusEmbeddingTests
{
    private const string Setting = "OpenEhr:Api:Compatibility:EmbedEhrStatusInEhr";
    private const string Created = "2026-03-01T10:00:00.123+00:00";
    private const string EhrId = "7d44b88c-4199-4bad-97dc-d78268e01398";
    private const string SubjectQuery = "subject_id=ins01&subject_namespace=examples";

    private readonly ManualClock _clock = new(DateTimeOffset.Parse(Created, CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task GivenTheSettingOffOrAbsent_WhenAnEhrIsRead_ThenTheBodyIsTheSpecResourceByteForByte(string? value)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(_clock.Register);
        if (value is not null)
        {
            factory.WithSetting(Setting, value);
        }

        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Put, $"{SingleTenantBase}/ehr/{EhrId}");
        string statusUid = await CurrentStatusUidAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{SingleTenantBase}/ehr/{EhrId}");

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe(
            $$$"""{"_type":"EHR","system_id":{"_type":"HIER_OBJECT_ID","value":"ignixa-openehr"},"ehr_id":{"_type":"HIER_OBJECT_ID","value":"{{{EhrId}}}"},"ehr_status":{"_type":"OBJECT_REF","namespace":"local","type":"EHR_STATUS","id":{"_type":"OBJECT_VERSION_ID","value":"{{{statusUid}}}"}},"time_created":{"_type":"DV_DATE_TIME","value":"{{{Created}}}"}}""");
    }

    [Fact]
    public async Task GivenTheSettingOn_WhenAnEhrIsCreatedWithPreferRepresentation_ThenItsEhrStatusIsTheCommittedStatus()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{SingleTenantBase}/ehr", EhrStatuses.WithSubject("ins01"), Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        string ehrId = response.ETagUid();
        using JsonDocument body = await response.ReadJsonAsync();
        await AssertEmbeddedCurrentStatusAsync(client, body.RootElement, ehrId);
    }

    [Fact]
    public async Task GivenTheSettingOn_WhenAnEhrIsCreatedWithAnIdAndPreferRepresentation_ThenItsEhrStatusIsTheCommittedStatus()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{SingleTenantBase}/ehr/{EhrId}", EhrStatuses.WithSubject("ins01"), Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using JsonDocument body = await response.ReadJsonAsync();
        await AssertEmbeddedCurrentStatusAsync(client, body.RootElement, EhrId);
    }

    [Theory]
    [InlineData($"/ehr/{EhrId}")]
    [InlineData($"/ehr?{SubjectQuery}")]
    public async Task GivenTheSettingOnAndAnUpdatedStatus_WhenTheEhrIsRead_ThenItsEhrStatusIsTheUpdatedStatus(string route)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Put, $"{SingleTenantBase}/ehr/{EhrId}", EhrStatuses.WithSubject("ins01"));
        string first = await CurrentStatusUidAsync(client);
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put, $"{SingleTenantBase}/ehr/{EhrId}/ehr_status", EhrStatuses.WithSubject("ins01"), Header("If-Match", $"\"{first}\""));

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{SingleTenantBase}{route}");

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        update.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        update.ETagUid().ShouldBe(first[..^1] + "2");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = await response.ReadJsonAsync();
        string embeddedUid = await AssertEmbeddedCurrentStatusAsync(client, body.RootElement, EhrId);
        embeddedUid.ShouldBe(update.ETagUid());
    }

    // The EHR resource keeps its other properties in their order; ehr_status is the latest EHR_STATUS exactly as its own
    // read writes it (its uid that version's uid), not an OBJECT_REF.
    private static async Task<string> AssertEmbeddedCurrentStatusAsync(HttpClient client, JsonElement ehr, string ehrId)
    {
        using HttpResponseMessage status = await client.SendJsonAsync(HttpMethod.Get, $"{SingleTenantBase}/ehr/{ehrId}/ehr_status");
        status.StatusCode.ShouldBe(HttpStatusCode.OK);
        string statusUid = status.ETagUid();

        ehr.EnumerateObject().Select(property => property.Name).ShouldBe(["_type", "system_id", "ehr_id", "ehr_status", "time_created"]);
        ehr.GetProperty("_type").GetString().ShouldBe("EHR");
        ehr.GetProperty("system_id").GetProperty("value").GetString().ShouldBe("ignixa-openehr");
        ehr.GetProperty("ehr_id").GetProperty("value").GetString().ShouldBe(ehrId);
        ehr.GetProperty("time_created").GetProperty("value").GetString().ShouldBe(Created);
        string timeCreated = ehr.GetProperty("time_created").GetRawText();
        timeCreated.ShouldContain("+00:00");
        timeCreated.ShouldNotContain("\\u002B00:00");
        JsonElement embedded = ehr.GetProperty("ehr_status");
        embedded.GetRawText().ShouldBe(await status.Content.ReadAsStringAsync());
        embedded.GetProperty("_type").GetString().ShouldBe("EHR_STATUS");
        string uid = embedded.GetProperty("uid").GetProperty("value").GetString().ShouldNotBeNull();
        uid.ShouldBe(statusUid);

        return uid;
    }

    private static async Task<string> CurrentStatusUidAsync(HttpClient client)
    {
        using HttpResponseMessage status = await client.SendJsonAsync(HttpMethod.Get, $"{SingleTenantBase}/ehr/{EhrId}/ehr_status");
        status.StatusCode.ShouldBe(HttpStatusCode.OK);

        return status.ETagUid();
    }

    private OpenEhrFactory Factory() => OpenEhrFactory.LocalDemo().WithContainer(_clock.Register).WithSetting(Setting, "true");
}
