// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Parses the compact value of <c>ctx/participation_identifiers:i</c>, <c>issuer::assigner::id::type</c> rows separated
/// by <c>;</c>, into an immutable <see cref="Ast.FlatIdentifierList"/>. The id is required; an empty optional component
/// is absent. There is no escaping: a component cannot hold <c>:</c> or <c>;</c>. Read only; writers emit the suffix form.
/// </summary>
/// <remarks>
/// The text is bounded before tokenizing: its UTF-16 length by <see cref="SdtFormatOptions.MaxValueBytes"/> (a lower
/// bound of its encoded size; <c>value-limit</c>) and its rows by <see cref="SdtFormatOptions.MaxArrayLength"/>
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
    public static FlatIdentifierListParseResult Parse(string text, SdtFormatOptions? options = null) => Parse(text, options, out _);

    /// <summary>As <see cref="Parse(string, SdtFormatOptions?)"/>, also reporting the work units spent (tokens and characters read).</summary>
    internal static FlatIdentifierListParseResult Parse(string text, SdtFormatOptions? options, out long workUnits)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= SdtFormatOptions.Default;
        workUnits = 0;
        if (text.Length > options.MaxValueBytes)
        {
            var excess = new SdtSpan(options.MaxValueBytes, text.Length - options.MaxValueBytes);
            return new FlatIdentifierListParseResult(SdtIssueCodes.LimitExceeded(SdtIssueCodes.ValueLimit, excess));
        }

        var tokenizer = new FlatIdentifierTokenizer(options.MaxArrayLength);
        var grammar = new FlatIdentifierGrammar(text.Length);
        try
        {
            return new FlatIdentifierListParseResult(grammar.Parse(tokenizer.Tokenize(text)));
        }
        catch (FlatParseAbortedException aborted)
        {
            return new FlatIdentifierListParseResult(aborted.Issue);
        }
        finally
        {
            workUnits = tokenizer.WorkUnits + grammar.WorkUnits;
        }
    }
}
