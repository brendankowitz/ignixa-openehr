// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// Size and shape guards over the caller's JSON DOM, applied to raw UTF-8 spans before anything is decoded, copied or
/// hashed (design section 7). Property names are decoded only when their escaped form can be within
/// <see cref="SdtFormatOptions.MaxKeyLength"/>; values are never decoded here.
/// </summary>
internal static class SdtJsonGuards
{
    // A JSON escape (\uXXXX) is the longest encoding of one UTF-16 code unit.
    private const int MaxEscapedBytesPerUnit = 6;

    /// <summary>Refuses an input larger than <see cref="SdtFormatOptions.MaxInputBytes"/> (<c>input-limit</c>).</summary>
    public static void CheckInput(JsonElement input, SdtContext context)
    {
        if (JsonMarshal.GetRawUtf8Value(input).Length > context.Options.MaxInputBytes)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.InputLimit, ordinal: null);
        }
    }

    /// <summary>
    /// Returns the decoded name of <paramref name="property"/>, charged as text and as the work of reading and parsing
    /// it. A name whose escaped form is longer than six bytes per allowed code unit is refused (<c>key-length-limit</c>)
    /// before it is decoded; one that is not valid UTF-16 is refused (<c>invalid-character</c>). A name within
    /// <see cref="SdtFormatOptions.MaxKeyLength"/> that holds a part the key tokenizer would stop in (a run of
    /// <see cref="FlatKeyTokenizer.MaxNameUnits"/> characters outside an index) is decoded only up to there: the key
    /// parser refuses that prefix exactly as it would the whole name, and the rest of the part is never copied or scanned.
    /// </summary>
    public static string Name(JsonProperty property, SdtContext context, int ordinal)
    {
        int maxKeyLength = context.Options.MaxKeyLength;
        ReadOnlySpan<byte> raw = JsonMarshal.GetRawUtf8PropertyName(property);
        if (raw.Length > (long)MaxEscapedBytesPerUnit * maxKeyLength)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.KeyLengthLimit, ordinal, new SdtSpan(maxKeyLength, 0));
        }

        context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(raw.Length), ordinal);
        string name;
        try
        {
            if (!TryMeasure(raw, out int length, out int partEnd))
            {
                throw new InvalidOperationException();
            }

            name = partEnd >= 0 && length <= maxKeyLength ? DecodePrefix(raw[..partEnd]) : property.Name;
        }
        catch (InvalidOperationException)
        {
            // A lone surrogate escape or malformed UTF-8 anywhere in the name; nothing of the name is kept.
            throw SdtRefusals.Refuse(SdtIssueCodes.InvalidCharacter, SdtIssueCodes.InvalidCharacterMessage, ordinal, kind: SdtIssueKind.Character, span: new SdtSpan(0, 0));
        }

        context.Ledger.ChargeText(name.Length, ordinal);
        context.Ledger.ChargeWork(name.Length, ordinal);
        return name;
    }

    /// <summary>
    /// Checks the value of a field whose key ends with <paramref name="suffixes"/>: a primitive within
    /// <see cref="SdtFormatOptions.MaxValueBytes"/>, or, for a <c>|raw</c> key only, an object within that size and
    /// <see cref="SdtFormatOptions.MaxDepth"/> counted from <paramref name="depth"/>, the depth the object itself sits at.
    /// </summary>
    public static void CheckValue(JsonElement value, ImmutableArray<FlatSuffix> suffixes, SdtContext context, int ordinal, int depth)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object when SdtField.IsRawKey(suffixes):
                CheckSize(value, context, ordinal);
                CheckFragment(value, context, ordinal, depth);
                return;
            case JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False:
                foreach (FlatSuffix suffix in suffixes)
                {
                    if (suffix.Name == SdtField.RawSuffix)
                    {
                        throw SdtRefusals.Raw(ordinal, span: suffix.Span);
                    }
                }

                CheckSize(value, context, ordinal);
                return;
            default:
                throw SdtRefusals.Shape(ordinal);
        }
    }

    /// <summary>
    /// Reads the escaped name once, copying nothing: its decoded <paramref name="length"/> in UTF-16 code units and, in
    /// <paramref name="partEnd"/>, the escaped byte offset just past the first whole scalars of a run between separators
    /// (<c>/</c>, <c>|</c>, <c>:</c>) that reach <see cref="FlatKeyTokenizer.MaxNameUnits"/> units, or -1. The run after
    /// a <c>:</c> is an index and is not bounded, as in the tokenizer. Any character other than a separator extends a
    /// run: the tokenizer stops at an invalid character before the offset, so the prefix refuses as the name would.
    /// False when the name is not valid UTF-16 (a lone surrogate escape) or UTF-8.
    /// </summary>
    private static bool TryMeasure(ReadOnlySpan<byte> raw, out int length, out int partEnd)
    {
        length = 0;
        partEnd = -1;
        int run = 0;
        bool bounded = true;
        int at = 0;
        while (at < raw.Length)
        {
            int value;
            int units = 1;
            if (raw[at] == (byte)'\\')
            {
                value = Unescape(raw, ref at);
                if (char.IsHighSurrogate((char)value) && at + 1 < raw.Length && raw[at] == (byte)'\\' && raw[at + 1] == (byte)'u')
                {
                    int next = at;
                    if (char.IsLowSurrogate((char)Unescape(raw, ref next)))
                    {
                        at = next;
                        units = 2;
                    }
                }

                if (units == 1 && char.IsSurrogate((char)value))
                {
                    return false;
                }
            }
            else
            {
                if (Rune.DecodeFromUtf8(raw[at..], out Rune rune, out int consumed) != OperationStatus.Done)
                {
                    return false;
                }

                at += consumed;
                value = rune.Value;
                units = rune.Utf16SequenceLength;
            }

            length += units;
            if (value is '/' or '|' or ':')
            {
                run = 0;
                bounded = value != ':';
            }
            else if ((run += units) >= FlatKeyTokenizer.MaxNameUnits && bounded && partEnd < 0)
            {
                partEnd = at;
            }
        }

        return true;
    }

    // One escape of a valid JSON string (System.Text.Json has validated the document): its UTF-16 code unit.
    private static int Unescape(ReadOnlySpan<byte> raw, ref int at)
    {
        byte escaped = raw[at + 1];
        if (escaped != (byte)'u')
        {
            at += 2;
            return escaped switch
            {
                (byte)'b' => '\b',
                (byte)'f' => '\f',
                (byte)'n' => '\n',
                (byte)'r' => '\r',
                (byte)'t' => '\t',
                _ => escaped,
            };
        }

        int value = int.Parse(raw.Slice(at + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        at += 6;
        return value;
    }

    // Decodes a prefix that ends after a whole escape or scalar with System.Text.Json, as the whole name would be.
    private static string DecodePrefix(ReadOnlySpan<byte> prefix)
    {
        byte[] quoted = new byte[prefix.Length + 2];
        quoted[0] = quoted[^1] = (byte)'"';
        prefix.CopyTo(quoted.AsSpan(1));
        var reader = new Utf8JsonReader(quoted);
        reader.Read();
        return reader.GetString()!;
    }

    /// <summary>Refuses a JSON value that is not a non-empty object, the value of an occurrence or context object.</summary>
    public static void CheckObject(JsonElement value, SdtContext context, int? ordinal)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw SdtRefusals.Shape(ordinal);
        }

        int count = value.GetPropertyCount();
        if (count == 0)
        {
            throw SdtRefusals.Shape(ordinal);
        }

        context.Ledger.ChargeKeys(count, ordinal);
    }

    private static void CheckSize(JsonElement value, SdtContext context, int ordinal)
    {
        int length = JsonMarshal.GetRawUtf8Value(value).Length;
        if (length > context.Options.MaxValueBytes)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.ValueLimit, ordinal);
        }

        context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(length), ordinal);
    }

    /// <summary>
    /// Walks a canonical fragment iteratively, without decoding it, to bound its nesting and charge one unit per member
    /// and item. Its own fields are checked when it is deserialized.
    /// </summary>
    private static void CheckFragment(JsonElement fragment, SdtContext context, int ordinal, int depth)
    {
        var pending = new Stack<(JsonElement Value, int Depth)>();
        pending.Push((fragment, depth));
        while (pending.TryPop(out (JsonElement Value, int Depth) current))
        {
            if (current.Depth > context.Options.MaxDepth)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, ordinal);
            }

            if (current.Value.ValueKind == JsonValueKind.Object)
            {
                context.Ledger.ChargeWork(current.Value.GetPropertyCount(), ordinal);
                foreach (JsonProperty member in current.Value.EnumerateObject())
                {
                    PushContainer(pending, member.Value, current.Depth + 1);
                }
            }
            else
            {
                int length = current.Value.GetArrayLength();
                if (length > context.Options.MaxArrayLength)
                {
                    throw SdtLedger.Exceeded(SdtIssueCodes.ArrayLimit, ordinal);
                }

                context.Ledger.ChargeWork(length, ordinal);
                foreach (JsonElement item in current.Value.EnumerateArray())
                {
                    PushContainer(pending, item, current.Depth + 1);
                }
            }
        }
    }

    private static void PushContainer(Stack<(JsonElement Value, int Depth)> pending, JsonElement value, int depth)
    {
        if (value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
        {
            pending.Push((value, depth));
        }
    }
}
