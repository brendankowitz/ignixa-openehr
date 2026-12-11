// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net.Http.Headers;
using System.Text;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>Reads the vendored CNF templates and sends template requests.</summary>
internal static class Templates
{
    public const string MinimalEvaluationId = "minimal_evaluation.en.v1";
    public const string MinimalObservationId = "minimal_observation.en.v1";

    /// <summary>The bytes of a vendored minimal template, as copied to the test output.</summary>
    public static byte[] Bytes(string fileName) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "cnf", "templates", fileName));

    /// <summary>The text of a vendored minimal template (they are UTF-8 without a byte order mark).</summary>
    public static string Text(string fileName) => Encoding.UTF8.GetString(Bytes(fileName));

    public static async Task<HttpResponseMessage> UploadAsync(
        this HttpClient client,
        string basePath,
        byte[] body,
        string contentType = "application/xml",
        string? prefer = null,
        string? accept = null,
        string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{basePath}/definition/template/adl1.4");
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        request.Content = content;
        Decorate(request, prefer, accept, token);

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> GetTemplateAsync(this HttpClient client, string basePath, string templateId, string? accept = null, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{basePath}/definition/template/adl1.4/{Uri.EscapeDataString(templateId)}");
        Decorate(request, prefer: null, accept, token);

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> ListTemplatesAsync(this HttpClient client, string basePath, string? accept = null, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{basePath}/definition/template/adl1.4");
        Decorate(request, prefer: null, accept, token);

        return await client.SendAsync(request);
    }

    /// <summary>Decodes an XML response body by its charset, consuming a byte order mark as a client does.</summary>
    public static async Task<string> ReadXmlTextAsync(this HttpResponseMessage response)
    {
        string charset = response.Content.Headers.ContentType.ShouldNotBeNull().CharSet.ShouldNotBeNull();
        byte[] bytes = await response.Content.ReadAsByteArrayAsync();
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.GetEncoding(charset), detectEncodingFromByteOrderMarks: true);

        return await reader.ReadToEndAsync();
    }

    private static void Decorate(HttpRequestMessage request, string? prefer, string? accept, string? token)
    {
        if (prefer is not null)
        {
            request.Headers.TryAddWithoutValidation("Prefer", prefer);
        }

        if (accept is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept", accept);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }
}
