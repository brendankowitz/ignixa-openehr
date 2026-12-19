// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Parses the compact value of <c>ctx/participation_identifiers:i</c>, <c>issuer::assigner::id::type</c> rows separated
/// by <c>;</c>, into an immutable <see cref="Ast.FlatIdentifierList"/>. The id is required; an empty optional component
/// is absent. There is no escaping: a component cannot hold <c>:</c> or <c>;</c>. Read only; writers emit the suffix form.
/// </summary>
/// <remarks>
/// The text is bounded before tokenizing: its UTF-8 encoding by <see cref="SdtFormatOptions.MaxValueBytes"/>
/// (<c>value-limit</c>, reported at the first scalar past the limit) and its rows by <see cref="SdtFormatOptions.MaxArrayLength"/>
/// (<c>array-limit</c>, checked while tokenizing). Linear, no backtracking; a refusal is one positioned
/// <see cref="SdtIssue"/> with a fixed message that repeats nothing from the text. Thread-safe.
/// </remarks>
public static class FlatIdentifierListParser
{
    /// <summary>Parses <paramref name="text"/>, the decoded string value.</summary>
    /// <param name="text">The compact value with any JSON escaping already decoded.</param>
    /// <param name="options">Limits; <see langword="null"/> uses the defaults.</param>
    /// <returns>The list, or the one issue that refused it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static FlatIdentifierListParseResult Parse(string text, SdtFormatOptions? options = null) => Parse(text, options, static _ => { });

    /// <summary>
    /// As <see cref="Parse(string, SdtFormatOptions?)"/>, passing each unit of work (a character read, a token produced
    /// or consumed) to <paramref name="spend"/> before it is done. A refusal <paramref name="spend"/> throws propagates
    /// unchanged and ends the parse before the tokens and rows it would pay for are built.
    /// </summary>
    internal static FlatIdentifierListParseResult Parse(string text, SdtFormatOptions? options, Action<long> spend)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= SdtFormatOptions.Default;
        int overflow = ValueLimitOffset(text, options.MaxValueBytes);
        if (overflow >= 0)
        {
            return new FlatIdentifierListParseResult(SdtIssueCodes.LimitExceeded(SdtIssueCodes.ValueLimit, new SdtSpan(overflow, text.Length - overflow)));
        }

        var tokenizer = new FlatIdentifierTokenizer(options.MaxArrayLength, spend);
        var grammar = new FlatIdentifierGrammar(text.Length, spend);
        try
        {
            return new FlatIdentifierListParseResult(grammar.Parse(tokenizer.Tokenize(text)));
        }
        catch (FlatParseAbortedException aborted)
        {
            return new FlatIdentifierListParseResult(aborted.Issue);
        }
    }

    /// <summary>
    /// The offset of the first scalar that takes the UTF-8 encoding of <paramref name="text"/> past
    /// <paramref name="limit"/> bytes, or -1 when it fits. A text of at most a third of the limit in UTF-16 units fits
    /// without a count (a unit encodes to at most three bytes) and a text that fits is confirmed by one vectorised count;
    /// only an over-limit text is scanned, and the scan stops at the first excess scalar, so it reads at most
    /// <paramref name="limit"/> + 1 units. Text that is not well-formed counts as U+FFFD, as encoders write it.
    /// </summary>
    private static int ValueLimitOffset(string text, int limit)
    {
        if (text.Length <= limit / 3 || (text.Length <= limit && Encoding.UTF8.GetByteCount(text) <= limit))
        {
            return -1;
        }

        long bytes = 0;
        for (int offset = 0; offset < text.Length;)
        {
            _ = Rune.DecodeFromUtf16(text.AsSpan(offset), out Rune rune, out int consumed);
            bytes += rune.Utf8SequenceLength;
            if (bytes > limit)
            {
                return offset;
            }

            offset += consumed;
        }

        return -1;
    }
}
