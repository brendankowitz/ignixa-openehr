// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client.Tests.TestSupport;

/// <summary>A stream content that, asked for its stream, first copies all of <c>body</c> into memory, as a handler's own subclass may.</summary>
internal sealed class BufferingStreamContent(Stream body) : StreamContent(body)
{
    /// <summary>Gets whether the whole body was buffered.</summary>
    public bool Buffered { get; private set; }

    protected override async Task<Stream> CreateContentReadStreamAsync()
    {
        var buffer = new MemoryStream();
        await SerializeToStreamAsync(buffer, context: null);
        Buffered = true;
        buffer.Position = 0;
        return buffer;
    }
}
