// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Net.Http.Headers;

namespace Ignixa.OpenEhr.Client.Tests.TestSupport;

/// <summary>
/// A JSON content that only writes itself, as a handler's own content may: it has no read stream, so reading it as one makes
/// <see cref="HttpContent"/> buffer it whole. It writes <c>body</c>, then spaces to <c>length</c> in chunks, counting what was
/// accepted, and has no Content-Length. With <c>hangAtEnd</c> it then never ends and ignores its token.
/// </summary>
internal sealed class GeneratedContent : HttpContent
{
    private static readonly byte[] Spaces = Enumerable.Repeat((byte)' ', 256).ToArray();
    private readonly byte[] _body;
    private readonly long _length;
    private readonly Exception? _failAtEnd;
    private readonly bool _hangAtEnd;
    private readonly TaskCompletionSource _hanging = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GeneratedContent(byte[] body, long length = 0, bool hangAtEnd = false, Exception? failAtEnd = null)
    {
        _body = body;
        _length = length;
        _hangAtEnd = hangAtEnd;
        _failAtEnd = failAtEnd;
        Headers.ContentType = new MediaTypeHeaderValue("application/json");
    }

    public long BytesWritten { get; private set; }

    /// <summary>Completes when the content has started waiting at its end.</summary>
    public Task Hanging => _hanging.Task;

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        await stream.WriteAsync(_body);
        BytesWritten += _body.Length;
        while (BytesWritten < _length)
        {
            await stream.WriteAsync(Spaces);
            BytesWritten += Spaces.Length;
        }

        if (_failAtEnd is not null)
        {
            throw _failAtEnd;
        }

        if (_hangAtEnd)
        {
            _hanging.TrySetResult();
            await new TaskCompletionSource().Task;
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
