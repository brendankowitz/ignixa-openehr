// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Parses one FLAT field key, such as <c>vital_signs/body_temperature:0/any_event:0/temperature|magnitude</c> or
/// <c>ctx/language</c>, into an immutable <see cref="Ast.FlatKeyExpression"/>. This is syntax only: whether the key
/// addresses anything is decided against a web template later. The FLAT and STRUCTURED readers use this same parser
/// and its limits.
/// </summary>
/// <remarks>
/// Parsing is linear in the key length: the length is checked before tokenizing, the tokenizer reads each scalar once
/// and stops at the first separator past the segment or suffix limit or two units into a part past the identifier
/// limit, and the grammar never backtracks. A refusal is one
/// positioned <see cref="SdtIssue"/> whose message is fixed and repeats nothing from the key. Thread-safe.
/// </remarks>
public static class FlatKeyParser
{
    /// <summary>Parses <paramref name="text"/>, the decoded key.</summary>
    /// <param name="text">The key with any JSON escaping already decoded.</param>
    /// <param name="options">Limits; <see langword="null"/> uses the defaults.</param>
    /// <returns>The key, or the one issue that refused it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static FlatKeyParseResult Parse(string text, SdtFormatOptions? options = null) => Parse(text, options, out _);

    /// <summary>As <see cref="Parse(string, SdtFormatOptions?)"/>, also reporting the work units spent (tokens and characters read).</summary>
    internal static FlatKeyParseResult Parse(string text, SdtFormatOptions? options, out long workUnits)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= SdtFormatOptions.Default;
        workUnits = 0;
        if (text.Length > options.MaxKeyLength)
        {
            var excess = new SdtSpan(options.MaxKeyLength, text.Length - options.MaxKeyLength);
            return new FlatKeyParseResult(SdtIssueCodes.LimitExceeded(SdtIssueCodes.KeyLengthLimit, excess));
        }

        var tokenizer = new FlatKeyTokenizer(options.MaxSegments, options.MaxSuffixes);
        var grammar = new FlatKeyGrammar(text.Length, options.MaxIndex);
        try
        {
            return new FlatKeyParseResult(grammar.Parse(tokenizer.Tokenize(text)));
        }
        catch (FlatParseAbortedException aborted)
        {
            return new FlatKeyParseResult(aborted.Issue);
        }
        finally
        {
            workUnits = tokenizer.WorkUnits + grammar.WorkUnits;
        }
    }

    /// <summary>
    /// Parses one STRUCTURED property name with the same tokenizer, productions and limits as a key; see
    /// <see cref="Parsing.FlatKeyGrammar.ParseProperty"/>.
    /// </summary>
    /// <exception cref="FlatParseAbortedException">The name is malformed or over a limit; carries the one issue.</exception>
    internal static StructuredPropertyName ParseProperty(string text, StructuredPropertyRole role, SdtFormatOptions options)
    {
        if (text.Length > options.MaxKeyLength)
        {
            var excess = new SdtSpan(options.MaxKeyLength, text.Length - options.MaxKeyLength);
            throw new FlatParseAbortedException(SdtIssueCodes.LimitExceeded(SdtIssueCodes.KeyLengthLimit, excess));
        }

        var tokenizer = new FlatKeyTokenizer(options.MaxSegments, options.MaxSuffixes);
        var grammar = new FlatKeyGrammar(text.Length, options.MaxIndex);
        return grammar.ParseProperty(tokenizer.Tokenize(text), role);
    }
}
