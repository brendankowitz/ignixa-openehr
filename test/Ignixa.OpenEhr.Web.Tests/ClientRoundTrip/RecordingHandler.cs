// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Records the method, URI, <c>Content-Type</c> media type and body text of every POST and PUT the client sends, then passes the
/// request on, so a test can assert what the client wrote and not only what the server accepted.
/// </summary>
internal sealed class RecordingHandler : DelegatingHandler
{
    public ConcurrentQueue<Written> Writes { get; } = new();

    /// <summary>The single recorded write with <paramref name="method"/> whose path ends with <paramref name="pathSuffix"/>.</summary>
    public Written Single(HttpMethod method, string pathSuffix) =>
        Writes.Single(write => write.Method == method && write.Uri.AbsolutePath.EndsWith(pathSuffix, StringComparison.Ordinal));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Content is not null && (request.Method == HttpMethod.Post || request.Method == HttpMethod.Put))
        {
            string body = await request.Content.ReadAsStringAsync(cancellationToken);
            Writes.Enqueue(new Written(request.Method, request.RequestUri!, request.Content.Headers.ContentType?.MediaType, body));
        }

        return await base.SendAsync(request, cancellationToken);
    }

    public sealed record Written(HttpMethod Method, Uri Uri, string? MediaType, string Body);
}
