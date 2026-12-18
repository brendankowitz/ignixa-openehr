// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// A single value that keeps its kind: an interval bound (integer, decimal or text) or an input's default
/// value (any kind). A value of the wrong kind is never exposed, so <c>1</c> and <c>1.0</c> stay distinct.
/// </summary>
public sealed record WebTemplateScalar
{
    private readonly long _integer;
    private readonly double _decimal;
    private readonly string? _text;
    private readonly bool _boolean;

    private WebTemplateScalar(WebTemplateScalarKind kind, long integer = 0, double number = 0, string? text = null, bool boolean = false)
    {
        Kind = kind;
        _integer = integer;
        _decimal = number;
        _text = text;
        _boolean = boolean;
    }

    /// <summary>Gets the kind of value held.</summary>
    public WebTemplateScalarKind Kind { get; }

    /// <summary>Gets the whole number.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Kind"/> is not <see cref="WebTemplateScalarKind.WholeNumber"/>.</exception>
    public long IntegerValue => Kind == WebTemplateScalarKind.WholeNumber ? _integer : throw WrongKind(WebTemplateScalarKind.WholeNumber);

    /// <summary>Gets the real number.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Kind"/> is not <see cref="WebTemplateScalarKind.RealNumber"/>.</exception>
    public double DecimalValue => Kind == WebTemplateScalarKind.RealNumber ? _decimal : throw WrongKind(WebTemplateScalarKind.RealNumber);

    /// <summary>Gets the text.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Kind"/> is not <see cref="WebTemplateScalarKind.Text"/>.</exception>
    public string TextValue => Kind == WebTemplateScalarKind.Text ? _text! : throw WrongKind(WebTemplateScalarKind.Text);

    /// <summary>Gets the boolean.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Kind"/> is not <see cref="WebTemplateScalarKind.Boolean"/>.</exception>
    public bool BooleanValue => Kind == WebTemplateScalarKind.Boolean ? _boolean : throw WrongKind(WebTemplateScalarKind.Boolean);

    /// <summary>Creates a whole number value.</summary>
    public static WebTemplateScalar FromInteger(long value) => new(WebTemplateScalarKind.WholeNumber, integer: value);

    /// <summary>Creates a real number value.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN or an infinity, which JSON cannot hold.</exception>
    public static WebTemplateScalar FromDecimal(double value) =>
        double.IsFinite(value)
            ? new(WebTemplateScalarKind.RealNumber, number: value)
            : throw new ArgumentOutOfRangeException(nameof(value), "A decimal value must be finite.");

    /// <summary>Creates a text value.</summary>
    public static WebTemplateScalar FromText(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(WebTemplateScalarKind.Text, text: value);
    }

    /// <summary>Creates a boolean value.</summary>
    public static WebTemplateScalar FromBoolean(bool value) => new(WebTemplateScalarKind.Boolean, boolean: value);

    private InvalidOperationException WrongKind(WebTemplateScalarKind requested) =>
        new($"The value is {Kind}, not {requested}.");

    // The synthesized PrintMembers would read every property, and all but the active one throw.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"Kind = {Kind}, Value = ");
        switch (Kind)
        {
            case WebTemplateScalarKind.WholeNumber:
                builder.Append(CultureInfo.InvariantCulture, $"{_integer}");
                break;
            case WebTemplateScalarKind.RealNumber:
                builder.Append(CultureInfo.InvariantCulture, $"{_decimal}");
                break;
            case WebTemplateScalarKind.Text:
                builder.Append(_text);
                break;
            default:
                builder.Append(_boolean);
                break;
        }

        return true;
    }
}
