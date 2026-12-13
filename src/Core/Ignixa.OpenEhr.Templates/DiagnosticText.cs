// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ignixa.OpenEhr.Templates;

/// <summary>Interpolation captures fields, not formatted strings. Only the budget renders the captured parts.</summary>
[InterpolatedStringHandler]
internal sealed class DiagnosticText
{
    private readonly List<Part> _parts = [];

    public DiagnosticText(int literalLength, int formattedCount)
    {
    }

    public long Length { get; private set; }

    public static implicit operator DiagnosticText([ConstantExpected] string literal) => FromProse(literal);

    // Fixed rule prose, or a parser message already excerpted field by field. Charge its full length.
    public static DiagnosticText FromProse(string text)
    {
        var result = new DiagnosticText(0, 0);
        result.AppendLiteral(text);
        return result;
    }

    public void AppendLiteral(string text) => Add(new(DiagnosticField.Literal(text), null));

    public void AppendFormatted(string? field) => AppendFormatted(field.AsMemory());

    public void AppendFormatted(ReadOnlyMemory<char> field) => Add(new(DiagnosticField.Excerpt(field), null));

    public void AppendFormatted(int value) => Add(new(DiagnosticField.Number(value), null));

    public void AppendFormatted(char value) => Add(new(DiagnosticField.Character(value), null));

    public void AppendFormatted(DiagnosticPath path) => Add(new(default, path));

    public void AppendFormatted(DiagnosticText message)
    {
        _parts.AddRange(message._parts);
        Length += message.Length;
    }

    public static DiagnosticText JoinNames(IEnumerable<string> names)
    {
        DiagnosticText result = "";
        foreach (var name in names)
        {
            if (result.Length != 0)
            {
                result.AppendLiteral(", ");
            }

            result.AppendFormatted(name);
            if (result.Length > DiagnosticBudget.DefaultLimit)
            {
                break; // Already too large to admit. Do not retain the rest of the alternatives.
            }
        }

        return result;
    }

    internal void Write(Span<char> destination)
    {
        foreach (var part in _parts)
        {
            if (part.Path is { } path)
            {
                path.Write(destination);
            }
            else
            {
                part.Field.Write(destination);
            }

            destination = destination[(int)part.Length..];
        }
    }

    private void Add(Part part)
    {
        _parts.Add(part);
        Length += part.Length;
    }

    private readonly record struct Part(DiagnosticField Field, DiagnosticPath? Path)
    {
        public long Length => Path?.Length ?? Field.Length;
    }
}
