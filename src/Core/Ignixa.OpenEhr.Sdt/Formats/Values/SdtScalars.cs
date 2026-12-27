// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// Decodes the JSON scalar of one value part by the part's kind (design section 4): a string, a boolean, an integer
/// token within Int32 or Int64, a finite binary64 number, one RM Character, or canonical base64. Nothing is coerced:
/// a number is not a string, <c>1.0</c> is not an integer, and strings are kept as decoded, never trimmed. Every
/// refusal is <c>invalid-value</c> at the value's path, without the value. Text is charged as it is decoded.
/// </summary>
internal static class SdtScalars
{
    /// <summary>Returns part <paramref name="key"/> of <paramref name="input"/> as a string, or <see langword="null"/> when absent.</summary>
    public static string? String(SdtValueInput input, string key, SdtValueScope scope) =>
        input.Field(key) is { } field ? String(field, input, scope) : null;

    /// <summary>
    /// Returns part <paramref name="key"/> as an identifier (a code, a terminology, a language), or <see langword="null"/>
    /// when absent; see <see cref="Identifier(SdtStagedField, SdtValueInput, SdtValueScope)"/>.
    /// </summary>
    public static string? Identifier(SdtValueInput input, string key, SdtValueScope scope) =>
        input.Field(key) is { } field ? Identifier(field, input, scope) : null;

    /// <summary>
    /// Decodes a string part that is an identifier, as <see cref="String(SdtStagedField, SdtValueInput, SdtValueScope)"/>
    /// does, refusing one past <see cref="SdtIdentifiers.MaxLength"/> code units (<c>value-limit</c>): a token too long to
    /// decode to one before it is decoded, then the decoded text before anything looks it up.
    /// </summary>
    public static string Identifier(SdtStagedField field, SdtValueInput input, SdtValueScope scope)
    {
        if (field.Value.ValueKind == JsonValueKind.String && JsonMarshal.GetRawUtf8Value(field.Value).Length > SdtIdentifiers.MaxTokenBytes)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.ValueLimit, field.Ordinal);
        }

        string text = String(field, input, scope);
        SdtIdentifiers.CheckValue(text, field.Ordinal);
        return text;
    }

    /// <summary>Returns part <paramref name="key"/> as a boolean, or <see langword="null"/> when absent.</summary>
    public static bool? Boolean(SdtValueInput input, string key, SdtValueScope scope)
    {
        if (input.Field(key) is not { } field)
        {
            return null;
        }

        scope.Ledger.ChargeWork(1, field.Ordinal);
        return field.Value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw input.Invalid(field),
        };
    }

    /// <summary>Returns part <paramref name="key"/> as an Int32 integer token, or <see langword="null"/> when absent.</summary>
    public static int? Int32(SdtValueInput input, string key, SdtValueScope scope)
    {
        if (input.Field(key) is not { } field)
        {
            return null;
        }

        scope.Ledger.ChargeWork(1, field.Ordinal);
        return field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out int value) ? value : throw input.Invalid(field);
    }

    /// <summary>Returns part <paramref name="key"/> as an Int64 integer token, or <see langword="null"/> when absent.</summary>
    public static long? Int64(SdtValueInput input, string key, SdtValueScope scope)
    {
        if (input.Field(key) is not { } field)
        {
            return null;
        }

        scope.Ledger.ChargeWork(1, field.Ordinal);
        return field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt64(out long value) ? value : throw input.Invalid(field);
    }

    /// <summary>Returns part <paramref name="key"/> as a finite real, or <see langword="null"/> when absent.</summary>
    public static double? Real(SdtValueInput input, string key, SdtValueScope scope)
    {
        if (input.Field(key) is not { } field)
        {
            return null;
        }

        scope.Ledger.ChargeWork(1, field.Ordinal);
        return field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetDouble(out double value) && double.IsFinite(value)
            ? value
            : throw input.Invalid(field);
    }

    /// <summary>Returns part <paramref name="key"/> as one RM Character: a string of exactly one UTF-16 code unit that is not a surrogate.</summary>
    public static char? Character(SdtValueInput input, string key, SdtValueScope scope)
    {
        if (input.Field(key) is not { } field)
        {
            return null;
        }

        string text = String(field, input, scope);
        return text is [var single] && !char.IsSurrogate(single) ? single : throw input.Invalid(field);
    }

    /// <summary>
    /// Returns part <paramref name="key"/> as the octets of canonical base64: padded, of the base64 alphabet only (no
    /// whitespace, no URL alphabet) and with zero unused bits. The alphabet and padding are checked on the raw UTF-8 token,
    /// and the octet count computed and charged, before anything is decoded or allocated, so a refused value costs no copy
    /// of it; the value size itself was bounded when the field was read. A token with JSON escapes is decoded first.
    /// </summary>
    public static byte[]? Base64(SdtValueInput input, string key, SdtValueScope scope)
    {
        if (input.Field(key) is not { } field)
        {
            return null;
        }

        if (field.Value.ValueKind != JsonValueKind.String)
        {
            throw input.Invalid(field);
        }

        ReadOnlySpan<byte> token = JsonMarshal.GetRawUtf8Value(field.Value);
        scope.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(token.Length), field.Ordinal);
        token = token[1..^1];
        byte[]? escaped = token.Contains((byte)'\\') ? Encoding.UTF8.GetBytes(String(field, input, scope)) : null;
        return Decode(escaped ?? token, scope, field.Ordinal) ?? throw input.Invalid(field);
    }

    /// <summary>Decodes a string part, charging its raw size before and its decoded length after decoding.</summary>
    public static string String(SdtStagedField field, SdtValueInput input, SdtValueScope scope)
    {
        JsonElement value = field.Value;
        if (value.ValueKind != JsonValueKind.String)
        {
            throw input.Invalid(field);
        }

        scope.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(JsonMarshal.GetRawUtf8Value(value).Length), field.Ordinal);
        string text;
        try
        {
            text = value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            // An escaped lone surrogate is not valid Unicode; System.Text.Json refuses to decode it.
            throw input.Invalid(field);
        }

        scope.Ledger.ChargeText(text.Length, field.Ordinal);
        return text;
    }

    /// <summary>
    /// Decodes canonical base64 <paramref name="text"/> (UTF-8), or returns <see langword="null"/> when it is not: the
    /// length, alphabet and padding are checked before the octets are allocated.
    /// </summary>
    private static byte[]? Decode(ReadOnlySpan<byte> text, SdtValueScope scope, int ordinal)
    {
        int padding = text.EndsWith("=="u8) ? 2 : text.EndsWith("="u8) ? 1 : 0;
        if (text.Length % 4 != 0 || !IsAlphabet(text[..^padding]))
        {
            return null;
        }

        int length = (text.Length / 4 * 3) - padding;
        scope.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(length), ordinal);
        byte[] octets = new byte[length];

        // The decoder also refuses non-zero unused bits in the final quantum, so only the canonical encoding decodes.
        if (System.Buffers.Text.Base64.DecodeFromUtf8(text, octets, out _, out int written) != OperationStatus.Done || written != length)
        {
            return null;
        }

        return octets;
    }

    private static bool IsAlphabet(ReadOnlySpan<byte> text)
    {
        foreach (byte character in text)
        {
            if (!(char.IsAsciiLetterOrDigit((char)character) || character is (byte)'+' or (byte)'/'))
            {
                return false;
            }
        }

        return true;
    }
}
