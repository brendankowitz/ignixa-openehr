// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Ast;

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
    /// before it is decoded; one that is not valid UTF-16 is refused (<c>invalid-character</c>).
    /// </summary>
    public static string Name(JsonProperty property, SdtContext context, int ordinal)
    {
        int maxKeyLength = context.Options.MaxKeyLength;
        int rawLength = JsonMarshal.GetRawUtf8PropertyName(property).Length;
        if (rawLength > (long)MaxEscapedBytesPerUnit * maxKeyLength)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.KeyLengthLimit, ordinal, new SdtSpan(maxKeyLength, 0));
        }

        context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(rawLength), ordinal);
        string name;
        try
        {
            name = property.Name;
        }
        catch (InvalidOperationException)
        {
            // System.Text.Json refuses to unescape a lone surrogate; nothing of the name is kept.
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
