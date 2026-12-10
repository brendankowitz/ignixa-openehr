// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Templates;

/// <summary>Measures an input excerpt or an ordinal without allocating its printable representation.</summary>
internal readonly struct DiagnosticField
{
    public const int Limit = 128;
    private readonly ReadOnlyMemory<char> _text;
    private readonly int _number;
    private readonly Kind _kind;

    private DiagnosticField(ReadOnlyMemory<char> text, int number, Kind kind, int length) =>
        (_text, _number, _kind, Length) = (text, number, kind, length);

    public int Length { get; }

    public static DiagnosticField Excerpt(ReadOnlyMemory<char> text)
    {
        int length = text.Length;
        if (length > Limit)
        {
            const int cut = Limit - 3;
            length = char.IsSurrogatePair(text.Span[cut - 1], text.Span[cut]) ? Limit - 1 : Limit;
        }

        return new(text, 0, Kind.Text, length);
    }

    public static DiagnosticField Literal(string text) => new(text.AsMemory(), 0, Kind.Text, text.Length);

    public static DiagnosticField Character(char value) => new(default, value, Kind.Character, 1);

    public static DiagnosticField Number(int value)
    {
        int length = value < 0 ? 2 : 1;
        for (int n = value / 10; n != 0; n /= 10)
        {
            length++;
        }

        return new(default, value, Kind.Number, length);
    }

    public bool SameValue(DiagnosticField other, Action<long> spendWork)
    {
        if (_kind != other._kind || _number != other._number || _text.Length != other._text.Length)
        {
            return false;
        }

        spendWork(TextWork.Units(_text.Length));
        return _text.Span.SequenceEqual(other._text.Span);
    }

    public void Write(Span<char> destination)
    {
        if (_kind == Kind.Number)
        {
            _number.TryFormat(destination, out _, provider: CultureInfo.InvariantCulture);
        }
        else if (_kind == Kind.Character)
        {
            destination[0] = (char)_number;
        }
        else if (Length < _text.Length)
        {
            _text.Span[..(Length - 3)].CopyTo(destination);
            "...".CopyTo(destination[(Length - 3)..]);
        }
        else
        {
            _text.Span.CopyTo(destination);
        }
    }

    private enum Kind { Text, Number, Character }
}
