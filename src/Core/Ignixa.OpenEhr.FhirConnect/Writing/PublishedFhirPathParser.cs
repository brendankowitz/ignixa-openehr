// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ignixa.FhirPath.Expressions;
using Ignixa.FhirPath.Parser;
using Ignixa.OpenEhr.FhirConnect.Reading;
using IgnixaFhirPathParser = Ignixa.FhirPath.Parser.FhirPathParser;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// The writer's FHIR path subset (see <see cref="FhirPathParser"/>) read through the published Ignixa.FhirPath
/// tokenizer and parser: the same entry points, steps, chunks, completed prefix and refusal positions, with the
/// step values taken from the published syntax tree.
/// </summary>
/// <remarks>
/// <para>
/// The text is tokenized once; the recognizer then walks the tokens with the legacy parser's control flow, so a step is
/// accepted only where both the dialect's layout (ASCII names, spaces only inside <c>where()</c>, no comments,
/// backticks, operators or other literals) and the published token boundaries agree. Each accepted step's own source
/// span is then parsed by the published parser and its tree must be exactly the expected shape; the
/// <see cref="PathStep"/> is built from that tree. A step whose tree disagrees is refused at its position: there is no
/// fallback reading.
/// </para>
/// <para>
/// Before the published parser sees a step, the narrowings it would otherwise reject or misread are refused with fixed
/// messages: a <c>where()</c> integer outside Int32 (the parser reads the digits before the sign, so also
/// <c>-2147483648</c>), a decimal outside <see cref="decimal"/>, a name the grammar reserves (<c>and</c>, <c>or</c>,
/// <c>xor</c>, <c>implies</c>, <c>div</c>, <c>mod</c>, <c>true</c>, <c>false</c>; as a type name also <c>as</c>,
/// <c>is</c>, <c>in</c>, <c>contains</c>), a string escaping a UTF-16 surrogate, and a <c>where()</c> path longer than
/// <see cref="MaxWherePathNames"/> (the parser recurses once per name; the writer refuses such a path as too deep anyway).
/// </para>
/// <para>
/// Messages carry a position (source-relative, also for <see cref="ParseChunks"/>) and never the input text. Each call
/// owns its tokens and parser and runs under <see cref="CultureNeutral"/>, so calls are independent and thread-safe.
/// </para>
/// </remarks>
internal sealed class PublishedFhirPathParser
{
    /// <summary>The most dotted names a <c>where()</c> path may have; the writer's depth budget is the same.</summary>
    public const int MaxWherePathNames = 64;

    private const string FhirNamespace = "FHIR.";

    private readonly string _text;
    private readonly Lexeme?[] _lexemes;
    private readonly IgnixaFhirPathParser _parser = new(preserveTrivia: false);
    private int _position;

    private PublishedFhirPathParser(string text, int start)
    {
        _text = text;
        _position = start;
        _lexemes = Tokenize(text, start);
    }

    private bool AtEnd => _position >= _text.Length;

    public static bool TryParse(string text, [NotNullWhen(true)] out IReadOnlyList<PathStep>? steps, [NotNullWhen(false)] out string? error)
    {
        var (parsed, refusal) = Run(text, 0, chunks: null);
        steps = refusal is null ? parsed : null;
        error = refusal;
        return refusal is null;
    }

    /// <summary>Parse the suffix after a mapping anchor, retaining each element and its qualifiers as one writer operation.</summary>
    public static IReadOnlyList<FhirPathChunk>? ParseChunks(string text, int start, out IReadOnlyList<PathStep> steps, out string? error)
    {
        List<FhirPathChunk> chunks = [];
        (var parsed, error) = Run(text, start, chunks);
        steps = parsed;
        return error is null ? chunks : null;
    }

    // On a refused write target, a bad suffix must not hide a preceding meta.security selection: the steps completed
    // before the refusal, including one appended before a refused second cast or a filter without an element.
    public static IReadOnlyList<PathStep> ParsedPrefix(string text) => Run(text, 0, chunks: null).Steps;

    private static (List<PathStep> Steps, string? Error) Run(string text, int start, List<FhirPathChunk>? chunks) =>
        CultureNeutral.Run(() =>
        {
            List<PathStep> steps = [];
            var error = new PublishedFhirPathParser(text, start).ParseSteps(steps, chunks);
            return (steps, error);
        });

    // The published tokens, indexed by the source position each starts at. Where tokenizing fails the tokens before the
    // failure are kept (the text up to it is tokenized again) and later positions have none, so the recognizer refuses
    // there, at the latest.
    private static Lexeme?[] Tokenize(string text, int start)
    {
        var lexemes = new Lexeme?[text.Length];
        var tokenizer = FhirPathTokenizer.CreateWithTrivia();
        var end = text.Length;
        while (start < end)
        {
            var tokens = tokenizer.TryTokenize(text[start..end]);
            if (tokens.HasValue)
            {
                foreach (var token in tokens.Value)
                {
                    var position = start + token.Span.Position.Absolute;
                    lexemes[position] = new(token.Kind, position + token.Span.Length);
                }

                break;
            }

            var failure = start + tokens.ErrorPosition.Absolute;
            if (failure >= end)
            {
                break;
            }

            end = failure;
        }

        return lexemes;
    }

    private static bool IsReserved(string name, bool typeName) =>
        name is "and" or "or" or "xor" or "implies" or "div" or "mod" or "true" or "false"
        || (typeName && name is "as" or "is" or "in" or "contains");

    // A node is read as the kind its visitor dispatch reports (several node classes derive from FunctionCall).
    private static bool Is<T>(Expression? expression, PublishedExpressionKind kind, [NotNullWhen(true)] out T? node)
        where T : Expression
    {
        node = expression is not null && PublishedExpressionClassifier.Classify(expression) == kind ? expression as T : null;
        return node is not null;
    }

    private static bool IsImplicitFocus(Expression? focus) => Is<ScopeExpression>(focus, PublishedExpressionKind.Scope, out var scope) && scope.ScopeName == "that";

    // The where() left side: a published Child chain over a root property, read without recursion.
    private static List<string>? ReadElementPath(Expression expression)
    {
        List<string> names = [];
        var node = expression;
        while (Is<ChildExpression>(node, PublishedExpressionKind.Child, out var child))
        {
            names.Add(child.ChildName);
            node = child.Focus;
        }

        if (!Is<PropertyAccessExpression>(node, PublishedExpressionKind.PropertyAccess, out var root) || root.Focus is not null)
        {
            return null;
        }

        names.Add(root.PropertyName);
        names.Reverse();
        return names;
    }

    private static bool IsNumber(Expression expression, string lexeme, bool fraction)
    {
        var node = expression;
        var digits = lexeme;
        if (lexeme[0] == '-')
        {
            if (!Is<UnaryExpression>(node, PublishedExpressionKind.Unary, out var negation) || negation.Operator != "-")
            {
                return false;
            }

            node = negation.Operand;
            digits = lexeme[1..];
        }

        return Is<ConstantExpression>(node, PublishedExpressionKind.Constant, out var constant) && (fraction
            ? constant.Value is decimal value && value == decimal.Parse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)
            : constant.Value is int whole && whole == int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture));
    }

    private static string Reserved(int position) => $"the name at position {position} is a reserved FHIRPath keyword";

    private static string Disagreement(int position) =>
        $"the published FHIRPath parser reads the step at position {position} differently";

    private string? ParseSteps(List<PathStep> steps, List<FhirPathChunk>? chunks)
    {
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
                    return $"an occurrence has more than one ofType()/as() step at position {start}";
                case PathStepKind.Type:
                    cast = true;
                    break;
                case PathStepKind.Where when element is null:
                    return $"where() must follow an element name at position {start}";
            }

            if (AtEnd)
            {
                chunks?.Add(new(element, _text[chunkStart.._position]));
                return null;
            }

            if (!TryConsume(FhirPathTokenKind.Dot))
            {
                return Unsupported();
            }

            if (AtEnd)
            {
                return $"the path ends with '.' at position {_position - 1}";
            }
        }
    }

    private string? ParseStep(List<PathStep> steps)
    {
        var start = _position;
        if (!TryReadName(out var name))
        {
            return Unsupported();
        }

        if (!TryConsume(FhirPathTokenKind.LeftParen))
        {
            return ParseElement(steps, start, name);
        }

        return name switch
        {
            "ofType" or "as" => ParseTypeArgument(steps, start, name),
            "where" => ParseWhereArgument(steps, start),
            _ => $"the function at position {start} is not supported (only ofType, as and where are)",
        };
    }

    private string? ParseElement(List<PathStep> steps, int start, string name)
    {
        if (IsReserved(name, typeName: false))
        {
            return Reserved(start);
        }

        if (!Is<PropertyAccessExpression>(ReadStep(start), PublishedExpressionKind.PropertyAccess, out var property) || property.Focus is not null || property.PropertyName != name)
        {
            return Disagreement(start);
        }

        steps.Add(PathStep.Element(property.PropertyName));
        return null;
    }

    private string? ParseTypeArgument(List<PathStep> steps, int start, string function)
    {
        var nameStart = _position;
        if (!TryReadName(out var type))
        {
            return $"{function}() needs a type name at position {_position}";
        }

        var qualified = type == "FHIR" && TryConsume(FhirPathTokenKind.Dot);
        if (qualified)
        {
            nameStart = _position;
            if (!TryReadName(out type))
            {
                return $"{function}() needs a type name at position {_position}";
            }
        }

        if (!TryConsume(FhirPathTokenKind.RightParen))
        {
            return $"{function}() takes a single type name; expected ')' at position {_position}";
        }

        if (IsReserved(type, typeName: true))
        {
            return Reserved(nameStart);
        }

        var expected = qualified ? FhirNamespace + type : type;
        if (!Is<FunctionCallExpression>(ReadStep(start), PublishedExpressionKind.FunctionCall, out var call)
            || call.FunctionName != function
            || !IsImplicitFocus(call.Focus)
            || call.Arguments is not [var argument]
            || !Is<IdentifierExpression>(argument, PublishedExpressionKind.Identifier, out var identifier)
            || identifier.Name != expected)
        {
            return Disagreement(start);
        }

        steps.Add(PathStep.Type(qualified ? identifier.Name[FhirNamespace.Length..] : identifier.Name));
        return null;
    }

    private string? ParseWhereArgument(List<PathStep> steps, int start)
    {
        SkipSpaces();
        List<(string Name, int Start)> path = [];
        do
        {
            var nameStart = _position;
            if (!TryReadName(out var name))
            {
                return $"where() needs an element path at position {_position}";
            }

            path.Add((name, nameStart));
        }
        while (TryConsume(FhirPathTokenKind.Dot));

        SkipSpaces();
        if (!TryConsume(FhirPathTokenKind.Equals))
        {
            return $"where() supports only path = 'literal'; expected '=' at position {_position}";
        }

        SkipSpaces();
        var literalStart = _position;
        var quoted = !AtEnd && _text[_position] == '\'';
        var surrogate = -1;
        var fraction = false;
        var error = quoted ? ReadStringLiteral(out surrogate) : ReadNumber(out fraction);
        if (error is not null)
        {
            return error;
        }

        var lexeme = _text[literalStart.._position];
        SkipSpaces();
        if (!TryConsume(FhirPathTokenKind.RightParen))
        {
            return $"where() supports only path = 'literal'; expected ')' at position {_position}";
        }

        error = RefuseNarrowing(path, literalStart, quoted ? null : lexeme, fraction, surrogate);
        if (error is not null)
        {
            return error;
        }

        if (!Is<FunctionCallExpression>(ReadStep(start), PublishedExpressionKind.FunctionCall, out var call)
            || call.FunctionName != "where"
            || !IsImplicitFocus(call.Focus)
            || call.Arguments is not [var argument]
            || !Is<BinaryExpression>(argument, PublishedExpressionKind.Binary, out var comparison)
            || comparison.Operator != "="
            || ReadElementPath(comparison.Left) is not { } names
            || !names.SequenceEqual(path.Select(name => name.Name), StringComparer.Ordinal))
        {
            return Disagreement(start);
        }

        // A number keeps its source spelling (the writer compares lexemes); the tree only confirms its value.
        string literal;
        if (quoted)
        {
            if (!Is<ConstantExpression>(comparison.Right, PublishedExpressionKind.Constant, out var constant) || constant.Value is not string value)
            {
                return Disagreement(start);
            }

            literal = value;
        }
        else if (IsNumber(comparison.Right, lexeme, fraction))
        {
            literal = lexeme;
        }
        else
        {
            return Disagreement(start);
        }

        steps.Add(PathStep.Where(names, literal));
        return null;
    }

    private static string? RefuseNarrowing(List<(string Name, int Start)> path, int literalStart, string? number, bool fraction, int surrogate)
    {
        if (path.Count > MaxWherePathNames)
        {
            return $"where() has more than {MaxWherePathNames} names in its path at position {path[MaxWherePathNames].Start}";
        }

        foreach (var (name, start) in path)
        {
            if (IsReserved(name, typeName: false))
            {
                return Reserved(start);
            }
        }

        var digits = number?.TrimStart('-');
        if (digits is not null && !fraction && !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return $"where() compares with an integer outside the 32-bit range at position {literalStart}";
        }

        if (digits is not null && fraction && !decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
        {
            return $"where() compares with a decimal outside the supported range at position {literalStart}";
        }

        return surrogate >= 0 ? $"where() compares with a string that escapes a UTF-16 surrogate at position {surrogate}" : null;
    }

    // The legacy number grammar, -?[0-9]+(.[0-9]+)? over ASCII digits, is read from the source: the published tokenizer
    // folds adjacent non-ASCII digits into the token and may stop inside it. A token reaching past the legacy number
    // leaves no token boundary at its end, so the ')' check that follows refuses exactly where the legacy parser does;
    // the parsed constant is checked against these digits once the step is read.
    private string? ReadNumber(out bool fraction)
    {
        var start = _position;
        fraction = false;
        var position = start < _text.Length && _text[start] == '-' ? start + 1 : start;
        var digits = CountDigits(position, _text.Length);
        if (digits == 0)
        {
            return NotALiteral(start);
        }

        position += digits;
        if (position < _text.Length && _text[position] == '.')
        {
            var fractionDigits = CountDigits(position + 1, _text.Length);
            if (fractionDigits == 0)
            {
                return NotALiteral(start);
            }

            position += 1 + fractionDigits;
            fraction = true;
        }

        _position = position;
        return null;
    }

    // The literal is read with the legacy escape rules: the published tokenizer refuses some of their failures as a whole,
    // without a position. Its value comes from the published tree once the step is read.
    private string? ReadStringLiteral(out int surrogate)
    {
        surrogate = -1;
        var quote = _position;
        var position = quote + 1;
        while (position < _text.Length && _text[position] != '\'')
        {
            if (_text[position] != '\\')
            {
                position++;
                continue;
            }

            var escape = position++;
            if (position >= _text.Length)
            {
                return $"the string literal ends inside an escape at position {escape}";
            }

            switch (_text[position++])
            {
                case '\'' or '"' or '`' or '\\' or '/' or 'f' or 'n' or 'r' or 't':
                    break;
                case 'u' when position + 4 <= _text.Length
                    && int.TryParse(_text.AsSpan(position, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code):
                    if (surrogate < 0 && char.IsSurrogate((char)code))
                    {
                        surrogate = escape;
                    }

                    position += 4;
                    break;
                default:
                    return $"unsupported escape at position {escape}";
            }
        }

        if (position >= _text.Length)
        {
            return $"the string literal is not terminated at position {quote}";
        }

        // The published tokenizer may read on past the legacy closing quote ('it''s' is one token there); ending at the
        // legacy quote leaves no token boundary in that case, so the ')' check refuses where the legacy parser does.
        _position = position + 1;
        return null;
    }

    private Expression? ReadStep(int start) => _parser.TryParse(_text[start.._position], out var tree, out _) ? tree : null;

    // A name is the ASCII letter-led prefix of a published name token; reserved spellings are refused by the caller.
    private bool TryReadName(out string name)
    {
        name = string.Empty;
        if (TokenAt(_position) is not { } token || !IsNameKind(token.Kind) || !char.IsAsciiLetter(_text[_position]))
        {
            return false;
        }

        var end = _position + 1;
        while (end < token.End && (char.IsAsciiLetterOrDigit(_text[end]) || _text[end] == '_'))
        {
            end++;
        }

        name = _text[_position..end];
        _position = end;
        return true;
    }

    private static bool IsNameKind(FhirPathTokenKind kind) => kind is FhirPathTokenKind.Identifier
        or FhirPathTokenKind.As or FhirPathTokenKind.Is or FhirPathTokenKind.In or FhirPathTokenKind.Contains
        or FhirPathTokenKind.And or FhirPathTokenKind.Or or FhirPathTokenKind.Xor or FhirPathTokenKind.Implies
        or FhirPathTokenKind.Div or FhirPathTokenKind.Mod or FhirPathTokenKind.BooleanLiteral;

    private int CountDigits(int from, int end)
    {
        var position = from;
        while (position < end && char.IsAsciiDigit(_text[position]))
        {
            position++;
        }

        return position - from;
    }

    private bool TryConsume(FhirPathTokenKind kind)
    {
        if (TokenAt(_position) is not { } token || token.Kind != kind)
        {
            return false;
        }

        _position = token.End;
        return true;
    }

    // Only ASCII spaces, as in the legacy dialect: a tab or other whitespace in the same token stops the skip.
    private void SkipSpaces()
    {
        while (TokenAt(_position) is { Kind: FhirPathTokenKind.Whitespace } space)
        {
            var start = _position;
            while (_position < space.End && _text[_position] == ' ')
            {
                _position++;
            }

            if (_position != space.End || _position == start)
            {
                return;
            }
        }
    }

    private Lexeme? TokenAt(int position) => position < _lexemes.Length ? _lexemes[position] : null;

    private string Unsupported() =>
        AtEnd ? $"the path ends unexpectedly at position {_position}" : $"unsupported construct at position {_position}";

    private static string NotALiteral(int position) => $"where() needs a single-quoted string or number at position {position}";

    private readonly record struct Lexeme(FhirPathTokenKind Kind, int End);
}
