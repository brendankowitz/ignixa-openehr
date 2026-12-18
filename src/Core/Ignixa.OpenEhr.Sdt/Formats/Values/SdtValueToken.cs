// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The JSON value of one emitted field: a string, boolean, integer, finite real or a canonical RM object for
/// <c>|raw</c>. The fragment is the caller's RM object, borrowed until it is written.
/// </summary>
internal readonly record struct SdtValueToken
{
    private SdtValueToken(SdtValueTokenKind kind, string? text = null, bool boolean = false, long integer = 0, double real = 0, object? fragment = null)
    {
        Kind = kind;
        Text = text;
        Boolean = boolean;
        Integer = integer;
        Real = real;
        Fragment = fragment;
    }

    public SdtValueTokenKind Kind { get; }

    public string? Text { get; }

    public bool Boolean { get; }

    public long Integer { get; }

    public double Real { get; }

    public object? Fragment { get; }

    public static SdtValueToken String(string text) => new(SdtValueTokenKind.String, text: text);

    public static SdtValueToken Bool(bool value) => new(SdtValueTokenKind.Boolean, boolean: value);

    public static SdtValueToken Integral(long value) => new(SdtValueTokenKind.Integer, integer: value);

    /// <summary>A real; the caller has checked it is finite.</summary>
    public static SdtValueToken Number(double value) => new(SdtValueTokenKind.Real, real: value);

    public static SdtValueToken Raw(object fragment) => new(SdtValueTokenKind.Fragment, fragment: fragment);

    /// <summary>Writes the value; a fragment that has no canonical form is refused (<c>unrepresentable</c>) at <paramref name="path"/>.</summary>
    public void WriteTo(Utf8JsonWriter writer, string path)
    {
        ArgumentNullException.ThrowIfNull(writer);
        switch (Kind)
        {
            case SdtValueTokenKind.String:
                writer.WriteStringValue(Text);
                break;
            case SdtValueTokenKind.Boolean:
                writer.WriteBooleanValue(Boolean);
                break;
            case SdtValueTokenKind.Integer:
                writer.WriteNumberValue(Integer);
                break;
            case SdtValueTokenKind.Real:
                writer.WriteNumberValue(Real);
                break;
            default:
                SdtRawFragment.Write(writer, Fragment!, path);
                break;
        }
    }
}
