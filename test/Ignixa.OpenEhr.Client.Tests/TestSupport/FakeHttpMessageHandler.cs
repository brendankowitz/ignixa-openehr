// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Ignixa.OpenEhr.Client.Tests.TestSupport;

/// <summary>
/// An in-memory server: records every request and answers with the next scripted response. Nothing reaches
/// the network. A request without a scripted response fails the test, so an unexpected extra request (a
/// retry, say) cannot pass unnoticed.
/// </summary>
internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<CancellationToken, Task<HttpResponseMessage>>> _responses = new();
    private readonly List<RecordedRequest> _requests = [];

    public IReadOnlyList<RecordedRequest> Requests => _requests;

    public RecordedRequest SingleRequest => _requests.ShouldHaveSingleItem();

    public FakeHttpMessageHandler Respond(HttpStatusCode status, string? body = null, string? contentType = "application/json", Action<HttpResponseMessage>? configure = null)
    {
        _responses.Enqueue(_ =>
        {
            var response = new HttpResponseMessage(status);
            if (body is not null)
            {
                response.Content = new StringContent(body, Encoding.UTF8);
                response.Content.Headers.ContentType = contentType is null ? null : MediaTypeHeaderValue.Parse(contentType);
            }

            configure?.Invoke(response);
            return Task.FromResult(response);
        });
        return this;
    }

    /// <summary>Answers with exactly <paramref name="body"/>, for encodings and byte order marks a string body cannot carry.</summary>
    public FakeHttpMessageHandler RespondBytes(HttpStatusCode status, byte[] body, string contentType)
        => Respond(status, configure: response =>
        {
            response.Content = new ByteArrayContent(body);
            response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        });

    public FakeHttpMessageHandler RespondWith(Func<CancellationToken, Task<HttpResponseMessage>> responder)
    {
        _responses.Enqueue(responder);
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, HeaderStringValues> header in request.Headers.NonValidated)
        {
            headers[header.Key] = header.Value.ToString();
        }

        string? body = null;
        byte[]? bodyBytes = null;
        if (request.Content is not null)
        {
            foreach (KeyValuePair<string, HeaderStringValues> header in request.Content.Headers.NonValidated)
            {
                headers[header.Key] = header.Value.ToString();
            }

            bodyBytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            body = await request.Content.ReadAsStringAsync(cancellationToken);
        }

        _requests.Add(new RecordedRequest(request.Method.Method, request.RequestUri!.AbsoluteUri, headers, body, bodyBytes));

        if (!_responses.TryDequeue(out Func<CancellationToken, Task<HttpResponseMessage>>? responder))
        {
            throw new InvalidOperationException($"No scripted response for request #{_requests.Count}: {request.Method} {request.RequestUri}.");
        }

        return await responder(cancellationToken);
    }
}
