// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>Sends JSON requests to the EHR endpoints and sets up EHRs, templates and compositions for them.</summary>
internal static class OpenEhrRequests
{
    public const string SingleTenantBase = "/openehr/v1";
    public const string Evaluation = "minimal_evaluation.opt";

    /// <summary>
    /// Sends <paramref name="method"/> to <paramref name="uri"/> with <paramref name="json"/> as an <c>application/json</c>
    /// body (none when null) and each header as given, unvalidated; the caller owns the response.
    /// </summary>
    public static async Task<HttpResponseMessage> SendJsonAsync(
        this HttpClient client,
        HttpMethod method,
        string uri,
        string? json = null,
        params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(method, uri);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        foreach ((string name, string value) in headers)
        {
            if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Authorization = AuthenticationHeaderValue.Parse(value);
            }
            else if (!request.Headers.TryAddWithoutValidation(name, value))
            {
                request.Content!.Headers.TryAddWithoutValidation(name, value);
            }
        }

        return await client.SendAsync(request);
    }

    /// <summary>A header pair for <see cref="SendJsonAsync"/>.</summary>
    public static (string Name, string Value) Header(string name, string value) => (name, value);

    public static (string Name, string Value) Bearer(string token) => ("Authorization", $"Bearer {token}");

    /// <summary>Creates an EHR with the default status and returns its id.</summary>
    public static async Task<string> CreateEhrAsync(this HttpClient client, string basePath = SingleTenantBase, params (string Name, string Value)[] headers)
    {
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, $"{basePath}/ehr", null, [.. headers, Header("Prefer", "return=identifier")]);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using JsonDocument body = await response.ReadJsonAsync();

        return body.RootElement.GetProperty("uid").GetString()!;
    }

    /// <summary>Uploads the vendored minimal evaluation template, which <see cref="Compositions.Evaluation"/> conforms to.</summary>
    public static async Task UploadEvaluationTemplateAsync(this HttpClient client, string basePath = SingleTenantBase, string? token = null)
    {
        using HttpResponseMessage response = await client.UploadAsync(basePath, Templates.Bytes(Evaluation), token: token);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    /// <summary>Commits <paramref name="composition"/> as a new composition and returns its version uid.</summary>
    public static async Task<string> CreateCompositionAsync(
        this HttpClient client,
        string ehrId,
        string composition,
        string basePath = SingleTenantBase,
        params (string Name, string Value)[] headers)
    {
        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{basePath}/ehr/{ehrId}/composition", composition, [.. headers, Header("Prefer", "return=identifier")]);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument body = await response.ReadJsonAsync();

        return body.RootElement.GetProperty("uid").GetString()!;
    }

    /// <summary>The unquoted content of a weak <c>ETag</c>.</summary>
    public static string ETagUid(this HttpResponseMessage response)
    {
        EntityTagHeaderValue tag = response.Headers.ETag.ShouldNotBeNull();
        tag.IsWeak.ShouldBeTrue();

        return tag.Tag.Trim('"');
    }

    /// <summary>The object id part of a version uid (<c>uuid::system::version</c>).</summary>
    public static string ObjectIdOf(string versionUid) => versionUid[..versionUid.IndexOf("::", StringComparison.Ordinal)];
}
