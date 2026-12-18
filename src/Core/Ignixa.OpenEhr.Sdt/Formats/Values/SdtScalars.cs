// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.InteropServices;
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
    /// whitespace, no URL alphabet) and with zero unused bits. The alphabet and padding are checked, and the octet count
    /// computed and charged, before anything is decoded; the value size itself was bounded when the field was read.
    /// </summary>
    public static byte[]? Base64(SdtValueInput input, string key, SdtValueScope scope)
    {
        if (input.Field(key) is not { } field)
        {
            return null;
        }

        string text = String(field, input, scope);
        int padding = text.EndsWith("==", StringComparison.Ordinal) ? 2 : text.EndsWith('=') ? 1 : 0;
        if (text.Length % 4 != 0 || !IsAlphabet(text.AsSpan(0, text.Length - padding)))
        {
            throw input.Invalid(field);
        }

        int length = (text.Length / 4 * 3) - padding;
        scope.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(length), field.Ordinal);
        byte[] octets = new byte[length];
        if (!Convert.TryFromBase64String(text, octets, out int written) || written != length || !HasZeroUnusedBits(text, octets, padding))
        {
            throw input.Invalid(field);
        }

        return octets;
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

    private static bool IsAlphabet(ReadOnlySpan<char> text)
    {
        foreach (char character in text)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character is '+' or '/'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when the final quantum re-encodes to itself, so its unused bits are zero and the encoding is the canonical one.</summary>
    private static bool HasZeroUnusedBits(string text, byte[] octets, int padding) =>
        padding == 0 || Convert.ToBase64String(octets, octets.Length - (3 - padding), 3 - padding).AsSpan().SequenceEqual(text.AsSpan(text.Length - 4));
}
