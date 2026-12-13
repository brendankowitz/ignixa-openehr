// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Parses the writer's FHIR path subset: dotted element names with <c>ofType(T)</c>, <c>as(T)</c> and
/// <c>where(a.b = literal)</c>. A type may carry the <c>FHIR.</c> namespace; literals are single-quoted strings
/// or signed decimal numbers. Everything else (other functions, indexers, operators, variables such
/// as <c>$resource</c> and <c>%resource</c>, the <c>^</c> parent operator) is rejected with the position it starts at.
/// </summary>
internal sealed class FhirPathParser
{
    private readonly string _text;
    private int _position;

    private FhirPathParser(string text) => _text = text;

    private bool AtEnd => _position >= _text.Length;

    private char Current => _text[_position];

    public static bool TryParse(string text, [NotNullWhen(true)] out IReadOnlyList<PathStep>? steps, [NotNullWhen(false)] out string? error)
    {
        var parser = new FhirPathParser(text);
        error = parser.ParseSteps(out var parsed);
        steps = error is null ? parsed : null;
        return error is null;
    }

    /// <summary>Parse the suffix after a mapping anchor, retaining each element and its qualifiers as one writer operation.</summary>
    public static IReadOnlyList<FhirPathChunk>? ParseChunks(string text, int start, out IReadOnlyList<PathStep> steps, out string? error)
    {
        var parser = new FhirPathParser(text) { _position = start };
        List<FhirPathChunk> chunks = [];
        error = parser.ParseSteps(out var parsed, chunks);
        steps = parsed;
        return error is null ? chunks : null;
    }

    // On a refused write target, a bad suffix must not hide a preceding meta.security selection.
    public static IReadOnlyList<PathStep> ParsedPrefix(string text)
    {
        new FhirPathParser(text).ParseSteps(out var steps);
        return steps;
    }

    private string? ParseSteps(out List<PathStep> steps, List<FhirPathChunk>? chunks = null)
    {
        steps = [];
        if (_text.Length == 0)
        {
            return null;
        }

        var chunkStart = _position;
        string? element = null;
        var cast = false;
        while (true)
        {
            var start = _position;
            var error = ParseStep(steps);
            if (error is not null)
            {
                return error;
            }

            var step = steps[^1];
            switch (step.Kind)
            {
                case PathStepKind.Element:
                    if (start != chunkStart)
                    {
                        chunks?.Add(new(element, _text[chunkStart..(start - 1)]));
                    }

                    chunkStart = start;
                    element = step.Name;
                    cast = false;
                    break;
                case PathStepKind.Type when cast:
                    return "an occurrence has more than one ofType()/as() step";
                case PathStepKind.Type:
                    cast = true;
                    break;
                case PathStepKind.Where when element is null:
                    return "where() must follow an element name";
            }

            if (AtEnd)
            {
                chunks?.Add(new(element, _text[chunkStart.._position]));
                return null;
            }

            if (Current != '.')
            {
                return Unsupported();
            }

            _position++;
            if (AtEnd)
            {
                return "the path ends with '.'";
            }
        }
    }

    private string? ParseStep(List<PathStep> steps)
    {
        if (!TryReadIdentifier(out var name))
        {
            return Unsupported();
        }

        if (AtEnd || Current != '(')
        {
            steps.Add(PathStep.Element(name));
            return null;
        }

        _position++;
        return name switch
        {
            "ofType" or "as" => ParseTypeArgument(steps, name),
            "where" => ParseWhereArgument(steps),
            _ => $"the function '{name}()' is not supported (only ofType, as and where are)",
        };
    }

    private string? ParseTypeArgument(List<PathStep> steps, string function)
    {
        if (!TryReadIdentifier(out var type))
        {
            return $"{function}() needs a type name at position {_position}";
        }

        if (type == "FHIR" && !AtEnd && Current == '.')
        {
            _position++;
            if (!TryReadIdentifier(out type))
            {
                return $"{function}() needs a type name at position {_position}";
            }
        }

        if (!TryConsume(')'))
        {
            return $"{function}() takes a single type name; expected ')' at position {_position}";
        }

        steps.Add(PathStep.Type(type));
        return null;
    }

    private string? ParseWhereArgument(List<PathStep> steps)
    {
        SkipSpaces();
        List<string> path = [];
        do
        {
            if (!TryReadIdentifier(out var name))
            {
                return $"where() needs an element path at position {_position}";
            }

            path.Add(name);
        }
        while (TryConsume('.'));

        SkipSpaces();
        if (!TryConsume('='))
        {
            return $"where() supports only path = 'literal'; expected '=' at position {_position}";
        }

        SkipSpaces();
        var error = !AtEnd && Current == '\'' ? ReadStringLiteral(out var literal) : ReadNumber(out literal);
        if (error is not null)
        {
            return error;
        }

        SkipSpaces();
        if (!TryConsume(')'))
        {
            return $"where() supports only path = 'literal'; expected ')' at position {_position}";
        }

        steps.Add(PathStep.Where(path, literal));
        return null;
    }

    private string? ReadNumber(out string literal)
    {
        var start = _position;
        TryConsume('-');
        literal = string.Empty;
        if (!ReadDigits() || (TryConsume('.') && !ReadDigits()))
        {
            return $"where() needs a single-quoted string or number at position {start}";
        }

        literal = _text[start.._position];
        return null;
    }

    private bool ReadDigits()
    {
        var start = _position;
        while (!AtEnd && char.IsAsciiDigit(Current))
        {
            _position++;
        }

        return _position != start;
    }

    private string? ReadStringLiteral(out string literal)
    {
        literal = string.Empty;
        if (!TryConsume('\''))
        {
            return $"where() compares with a string literal; expected ''' at position {_position}";
        }

        var builder = new StringBuilder();
        while (!AtEnd && Current != '\'')
        {
            if (Current != '\\')
            {
                builder.Append(Current);
                _position++;
                continue;
            }

            var error = ReadEscape(builder);
            if (error is not null)
            {
                return error;
            }
        }

        if (!TryConsume('\''))
        {
            return "the string literal is not terminated";
        }

        literal = builder.ToString();
        return null;
    }

    private string? ReadEscape(StringBuilder builder)
    {
        var start = _position;
        _position++;
        if (AtEnd)
        {
            return "the string literal ends inside an escape";
        }

        var escaped = Current;
        _position++;
        switch (escaped)
        {
            case '\'' or '"' or '`' or '\\' or '/':
                builder.Append(escaped);
                return null;
            case 'f':
                builder.Append('\f');
                return null;
            case 'n':
                builder.Append('\n');
                return null;
            case 'r':
                builder.Append('\r');
                return null;
            case 't':
                builder.Append('\t');
                return null;
            case 'u' when _position + 4 <= _text.Length
                && int.TryParse(_text.AsSpan(_position, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code):
                builder.Append((char)code);
                _position += 4;
                return null;
            default:
                return $"unsupported escape at position {start}";
        }
    }

    private bool TryReadIdentifier(out string identifier)
    {
        var start = _position;
        if (!AtEnd && char.IsAsciiLetter(Current))
        {
            _position++;
            while (!AtEnd && (char.IsAsciiLetterOrDigit(Current) || Current == '_'))
            {
                _position++;
            }
        }

        identifier = _text[start.._position];
        return identifier.Length > 0;
    }

    private bool TryConsume(char expected)
    {
        if (AtEnd || Current != expected)
        {
            return false;
        }

        _position++;
        return true;
    }

    private void SkipSpaces()
    {
        while (!AtEnd && Current == ' ')
        {
            _position++;
        }
    }

    private string Unsupported() =>
        AtEnd ? "the path ends unexpectedly" : $"unsupported construct at position {_position}";
}
