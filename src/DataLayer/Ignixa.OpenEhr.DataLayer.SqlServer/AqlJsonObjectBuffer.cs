// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Stages the text of one whole-object cell as UTF-8 in a pooled buffer, so its exact size is known and charged before
/// the retained copy is allocated and parsed.
/// </summary>
/// <remarks>
/// Reading stops at the first chunk that the budget cannot pay for, so a value far above the cap is never staged whole.
/// The buffer doubles as it grows, and one cell is staged at a time.
/// </remarks>
internal sealed class AqlJsonObjectBuffer : IDisposable
{
    /// <summary>
    /// Bytes charged per object beside its text: the object, its array's header and padding, and the reference in the
    /// row, at most 63 bytes on a 64-bit runtime.
    /// </summary>
    internal const int ObjectOverhead = 64;

    private const int ChunkChars = 4096;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private byte[] _buffer = [];
    private int _length;

    private AqlJsonObjectBuffer()
    {
    }

    /// <summary>Reads <paramref name="source"/> to its end. Nothing is charged yet.</summary>
    /// <exception cref="AqlNotSupportedException">The text is above the remaining budget.</exception>
    /// <exception cref="InvalidDataException">The text has an unpaired surrogate, so it has no UTF-8 form.</exception>
    public static async Task<AqlJsonObjectBuffer> ReadAsync(TextReader source, AqlResultBudget budget, CancellationToken cancellationToken)
    {
        var buffer = new AqlJsonObjectBuffer();
        char[] chunk = ArrayPool<char>.Shared.Rent(ChunkChars);
        try
        {
            // Stateful, so a surrogate pair may span two chunks.
            Encoder encoder = StrictUtf8.GetEncoder();
            int read;
            do
            {
                read = await source.ReadAsync(chunk.AsMemory(0, ChunkChars), cancellationToken).ConfigureAwait(false);
                buffer.Append(encoder, chunk.AsSpan(0, read), flush: read == 0, budget);
            }
            while (read > 0);

            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(chunk);
        }
    }

    /// <summary>Charges the text and <see cref="ObjectOverhead"/>, then copies and validates the text.</summary>
    /// <exception cref="InvalidDataException">The text is not one JSON object.</exception>
    public AqlJsonObject ToObject(AqlResultBudget budget)
    {
        budget.Charge((long)_length + ObjectOverhead);

        return AqlJsonObject.Create(_buffer.AsSpan(0, _length));
    }

    public void Dispose()
    {
        byte[] buffer = _buffer;
        _buffer = [];
        _length = 0;
        if (buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void Append(Encoder encoder, ReadOnlySpan<char> chars, bool flush, AqlResultBudget budget)
    {
        try
        {
            long needed = (long)_length + encoder.GetByteCount(chars, flush);
            if (needed + ObjectOverhead > budget.Remaining)
            {
                throw budget.Exceeded();
            }

            Reserve((int)needed);
            _length += encoder.GetBytes(chars, _buffer.AsSpan(_length), flush);
        }
        catch (EncoderFallbackException)
        {
            // Not kept as the inner exception: its message names the character.
            throw new InvalidDataException("The stored JSON text of an object has an unpaired surrogate.");
        }
    }

    private void Reserve(int needed)
    {
        if (needed <= _buffer.Length)
        {
            return;
        }

        byte[] larger = ArrayPool<byte>.Shared.Rent((int)Math.Min(Math.Max(needed, 2L * _buffer.Length), Array.MaxLength));
        _buffer.AsSpan(0, _length).CopyTo(larger);
        if (_buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
        }

        _buffer = larger;
    }
}
