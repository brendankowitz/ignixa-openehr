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
        (string message, IReadOnlyList<string> items) = await response.ShouldBeOpenEhrErrorWithItemsAsync(status);
        items.ShouldBeEmpty();

        return message;
    }

    /// <summary>
    /// Asserts the response is an openEHR error body whose items are <c>DV_CODED_TEXT</c> in the <c>local</c> terminology
    /// coded with the status, and returns the message and the items' values.
    /// </summary>
    public static async Task<(string Message, IReadOnlyList<string> Items)> ShouldBeOpenEhrErrorWithItemsAsync(this HttpResponseMessage response, int status)
    {
        ((int)response.StatusCode).ShouldBe(status);
        response.Content.Headers.ContentType.ShouldNotBeNull();
        response.Content.Headers.ContentType.MediaType.ShouldBe("application/json");

        string body = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;

        root.EnumerateObject().Select(property => property.Name).ShouldBe(["message", "code", "errors"]);
        root.GetProperty("code").GetInt32().ShouldBe(status);
        List<string> items = [];
        foreach (JsonElement item in root.GetProperty("errors").EnumerateArray())
        {
            item.GetProperty("_type").GetString().ShouldBe("DV_CODED_TEXT");
            item.GetProperty("defining_code").GetProperty("terminology_id").GetProperty("value").GetString().ShouldBe("local");
            item.GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe(status.ToString(System.Globalization.CultureInfo.InvariantCulture));
            items.Add(item.GetProperty("value").GetString()!);
        }

        return (root.GetProperty("message").GetString()!, items);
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
