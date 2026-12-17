// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Collects JSON output and refuses it as soon as the bytes handed to <see cref="Advance"/> would exceed the limit.
/// A <c>Utf8JsonWriter</c> only commits bytes it has produced, so a document of exactly the limit is accepted.
/// </summary>
/// <remarks>
/// The buffer grows to hold what the writer asks for. A request is sized from a string already held in memory, so
/// memory stays within the limit plus one request.
/// </remarks>
internal sealed class BoundedBufferWriter(int limit) : IBufferWriter<byte>
{
    internal const string LimitMessage = "The web template JSON output limit was exceeded.";
    private const int InitialCapacity = 1024;

    private byte[] _buffer = [];
    private int _written;

    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _written);

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > limit - _written)
        {
            throw OutputLimit();
        }

        _written += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return _buffer.AsMemory(_written);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return _buffer.AsSpan(_written);
    }

    private static WebTemplateGenerationException OutputLimit() => new(new WebTemplateIssue("/", "output-limit", LimitMessage));

    private void EnsureCapacity(int sizeHint)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        var required = (long)_written + Math.Max(sizeHint, 1);
        if (required <= _buffer.Length)
        {
            return;
        }

        if (required > Array.MaxLength)
        {
            throw OutputLimit();
        }

        // Double up to the limit plus this request, so a document near the limit does not overshoot by a whole doubling.
        var doubled = Math.Min(2L * _buffer.Length, (long)limit + sizeHint);
        var target = Math.Min(Math.Max(Math.Max(required, doubled), InitialCapacity), Array.MaxLength);
        Array.Resize(ref _buffer, (int)target);
    }
}
