// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net.Http.Headers;
using System.Text.Json;

namespace Ignixa.OpenEhr.Api.Tests;

internal static class HttpResponseAssertions
{
    /// <summary>Asserts the response is an openEHR error body and returns its message.</summary>
    public static async Task<string> ShouldBeOpenEhrErrorAsync(this HttpResponseMessage response, int status)
    {
        ((int)response.StatusCode).ShouldBe(status);
        response.Content.Headers.ContentType.ShouldNotBeNull();
        response.Content.Headers.ContentType.MediaType.ShouldBe("application/json");

        string body = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;

        root.EnumerateObject().Select(property => property.Name).ShouldBe(["message", "code", "errors"]);
        root.GetProperty("code").GetInt32().ShouldBe(status);
        root.GetProperty("errors").GetArrayLength().ShouldBe(0);

        return root.GetProperty("message").GetString()!;
    }

    public static async Task<JsonDocument> ReadJsonAsync(this HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    /// <summary>Sends a GET for <paramref name="uri"/>, with a bearer token when given; the caller owns the response.</summary>
    public static async Task<HttpResponseMessage> SendGetAsync(this HttpClient client, string uri, string? token = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, uri);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request);
    }

    /// <summary>Sends an OPTIONS request for <paramref name="uri"/> and disposes the request; the caller owns the response.</summary>
    public static async Task<HttpResponseMessage> SendOptionsAsync(this HttpClient client, string uri)
    {
        using HttpRequestMessage request = new(HttpMethod.Options, uri);

        return await client.SendAsync(request);
    }
}
