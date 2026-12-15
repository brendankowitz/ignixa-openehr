// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// A supplied JSON scalar as the source reads it: a string, a finite number or a boolean. It is read from a parsed
/// value's own JSON, or from the CLR value of a programmatic one (a string, a boolean or a primitive number), never by
/// running a serializer: a caller's converter is caller code, and its output cannot be shown to be the value. Any other
/// CLR value (a date, a GUID, a char, an object, a parsed object or array wrapped as a value) is opaque.
/// </summary>
/// <param name="Kind">The JSON kind: <see cref="JsonValueKind.String"/>, <see cref="JsonValueKind.Number"/>, <see cref="JsonValueKind.True"/> or <see cref="JsonValueKind.False"/>.</param>
/// <param name="Text">A string's text (null when a parsed string escapes a lone surrogate, so it is no text), or a number's JSON text.</param>
internal readonly record struct SourceScalar(JsonValueKind Kind, string? Text)
{
    /// <summary>Reads <paramref name="value"/>; false when it is opaque or a non-finite number, which have no JSON form.</summary>
    public static bool TryRead(JsonValue value, out SourceScalar scalar)
    {
        scalar = default;
        if (value.TryGetValue<JsonElement>(out var element))
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    scalar = new(JsonValueKind.String, StringOf(element));
                    return true;
                case JsonValueKind.Number:
                    scalar = new(JsonValueKind.Number, Encoding.UTF8.GetString(JsonMarshal.GetRawUtf8Value(element)));
                    return true;
                case JsonValueKind.True or JsonValueKind.False:
                    scalar = new(element.ValueKind, null);
                    return true;
                default:
                    return false;
            }
        }

        string? number = null;
        if (value.TryGetValue<string>(out var text))
        {
            scalar = new(JsonValueKind.String, text);
            return true;
        }

        if (value.TryGetValue<bool>(out var flag))
        {
            scalar = new(flag ? JsonValueKind.True : JsonValueKind.False, null);
            return true;
        }

        if (value.TryGetValue<int>(out var i32))
        {
            number = i32.ToString(CultureInfo.InvariantCulture);
        }
        else if (value.TryGetValue<long>(out var i64))
        {
            number = i64.ToString(CultureInfo.InvariantCulture);
        }
        else if (value.TryGetValue<decimal>(out var m))
        {
            number = m.ToString(CultureInfo.InvariantCulture);
        }
        else if (value.TryGetValue<double>(out var d))
        {
            number = double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : null;
        }
        else if (value.TryGetValue<float>(out var f))
        {
            number = float.IsFinite(f) ? f.ToString("R", CultureInfo.InvariantCulture) : null;
        }
        else if (value.TryGetValue<short>(out var i16))
        {
            number = i16.ToString(CultureInfo.InvariantCulture);
        }
        else if (value.TryGetValue<byte>(out var u8))
        {
            number = u8.ToString(CultureInfo.InvariantCulture);
        }
        else if (value.TryGetValue<sbyte>(out var i8))
        {
            number = i8.ToString(CultureInfo.InvariantCulture);
        }
        else if (value.TryGetValue<ushort>(out var u16))
        {
            number = u16.ToString(CultureInfo.InvariantCulture);
        }
        else if (value.TryGetValue<uint>(out var u32))
        {
            number = u32.ToString(CultureInfo.InvariantCulture);
        }
        else if (value.TryGetValue<ulong>(out var u64))
        {
            number = u64.ToString(CultureInfo.InvariantCulture);
        }

        scalar = new(JsonValueKind.Number, number);
        return number is not null;
    }

    /// <summary>Returns the scalar as a JSON value of the reader's own, or null for a string that is no text.</summary>
    public JsonValue? ToJson() => Kind switch
    {
        JsonValueKind.String => Text is null ? null : JsonValue.Create(Text),
        JsonValueKind.True => JsonValue.Create(true),
        JsonValueKind.False => JsonValue.Create(false),
        _ => JsonNode.Parse(Text!)!.AsValue(), // A number keeps its exact text (1.50).
    };

    // A parsed string that escapes a lone surrogate cannot be read as text.
    private static string? StringOf(JsonElement element)
    {
        try
        {
            return element.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
