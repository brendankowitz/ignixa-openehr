// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// A read-only, forward-only view of a caller's stream that fails once more than <paramref name="maxBytes"/> bytes have
/// been read, so an oversized document is rejected without buffering it. The wrapped stream is not disposed.
/// </summary>
internal sealed class SizeLimitedReadStream(Stream inner, long maxBytes) : Stream
{
    private long _read;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));

    public override int ReadByte()
    {
        var value = inner.ReadByte();
        Count(value < 0 ? 0 : 1);
        return value;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private int Count(int bytesRead)
    {
        _read += bytesRead;
        return _read <= maxBytes
            ? bytesRead
            : throw new OpenEhrXmlException(
                string.Create(CultureInfo.InvariantCulture, $"The document is larger than the maximum of {maxBytes} bytes"),
                RmXmlPath.Document.ToString());
    }
}
