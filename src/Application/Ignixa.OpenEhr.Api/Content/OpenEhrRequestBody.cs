// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>Reads a request body into memory within a byte limit.</summary>
public static class OpenEhrRequestBody
{
    private const int ChunkSize = 64 * 1024;

    /// <summary>
    /// Returns the whole body, or null when it is longer than <paramref name="maxBytes"/>. A declared
    /// <c>Content-Length</c> over the limit is refused without reading; otherwise reading stops at the first byte past
    /// the limit (at most <paramref name="maxBytes"/> + 1 bytes are read), so an oversized body is never buffered. The
    /// buffer starts at no more than 64 KiB and grows with the bytes actually read: a declared length within the limit
    /// is only the client's claim and allocates nothing until its bytes arrive.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is negative or <see cref="Array.MaxLength"/> or more.</exception>
    public static async Task<byte[]?> ReadAsync(HttpRequest request, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(maxBytes, Array.MaxLength);

        if (request.ContentLength > maxBytes)
        {
            return null;
        }

        long initialCapacity = Math.Min(request.ContentLength ?? ChunkSize, ChunkSize);
        var body = new ArrayBufferWriter<byte>((int)Math.Clamp(initialCapacity, 1, maxBytes + 1));
        long remaining = maxBytes + 1;
        while (remaining > 0)
        {
            Memory<byte> chunk = body.GetMemory((int)Math.Min(ChunkSize, remaining))[..(int)Math.Min(ChunkSize, remaining)];
            int read = await request.Body.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                return body.WrittenSpan.ToArray();
            }

            body.Advance(read);
            remaining -= read;
        }

        return null;
    }
}
