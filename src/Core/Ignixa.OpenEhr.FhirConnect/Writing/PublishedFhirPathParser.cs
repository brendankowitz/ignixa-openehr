// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ignixa.FhirPath.Expressions;
using Ignixa.FhirPath.Parser;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Superpower.Model;
using IgnixaFhirPathParser = Ignixa.FhirPath.Parser.FhirPathParser;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Parses the writer's FHIR path subset through the published Ignixa.FhirPath tokenizer and parser: dotted element
/// names with <c>ofType(T)</c>, <c>as(T)</c> and <c>where(a.b = literal)</c>, where a type may carry the <c>FHIR.</c>
/// namespace and a literal is a single-quoted string or a signed decimal number. Everything else (other functions,
/// indexers, operators, variables such as <c>$resource</c> and <c>%resource</c>, the <c>^</c> parent operator) is
/// refused with the position it starts at. Every step value is taken from the published syntax tree.
/// </summary>
/// <remarks>
/// <para>
/// The text is tokenized once by the published tokenizer, and once more up to the offset where it refuses the text.
/// Each token is cut to the longest prefix the dialect spells (ASCII letter-led names, runs of spaces, ASCII digits, a
/// single-quoted string up to its closing quote); the first token that is cut short, or text the tokenizer refuses,
/// ends the token stream there. The steps are matched over those tokens by kind alone, which also decides where a
/// refusal is positioned. Each matched step's own source span is then parsed once by the published parser and lowered
/// from its tree. A mismatch in tree shape, name spelling, or number spans, or a tokenizer result that contradicts
/// recovery, is an invariant failure (<see cref="UnreachableException"/> with fixed text), never a fallback reading.
/// </para>
/// <para>
/// A refused <c>where()</c> literal is diagnosed by scanning it with the dialect's literal rules, which only words the
/// refusal: the tokenizer refuses a bad string as a whole at its opening quote and folds non-ASCII digits into a number.
/// </para>
/// <para>
/// Before the published parser sees a matched step, the narrowings it would reject or misread are refused with fixed
/// messages: a name the grammar reserves (<c>and</c>, <c>or</c>, <c>xor</c>, <c>implies</c>, <c>div</c>, <c>mod</c>,
/// <c>true</c>, <c>false</c>; as a type name also <c>as</c>, <c>is</c>, <c>in</c>, <c>contains</c>), a
/// <c>where()</c> integer outside Int32 or equal to its minimum (the parser reads the unsigned magnitude before the
/// sign), a decimal outside <see cref="decimal"/>, a string escaping a UTF-16 surrogate (paired or lone), and parse-time
/// rule (e): a <c>where()</c> path of more than <see cref="MaxWherePathNames"/> names.
/// </para>
/// <para>
/// Messages carry a source-relative position (also for <see cref="ParseChunks"/>) and never the input text. Each
/// synchronous call owns its tokens, cursor and ASTs and runs under <see cref="CultureNeutral"/>. Only the published
/// grammar objects are reused, on the thread that created them.
/// </para>
/// </remarks>
internal sealed class PublishedFhirPathParser
{
    /// <summary>
    /// Parse-time rule (e): the most dotted names a <c>where()</c> path may have. The published parser reads a path as a
    /// nested chain, so this bounds the one parse of the step; it is independent of the writer's remaining depth, which
    /// governs paths within the cap later. One call level plus the measured cost of a longer dotted chain gives an
    /// estimated upper bound of about 135 KiB; see the README for the measurement scope.
    /// </summary>
    public const int MaxWherePathNames = 64;

    private const string FhirNamespace = "FHIR.";

    // Every 0.6.108 factory call builds a tokenizer; the parser holds configuration and builds a new AST per invocation.
    // Keep these synchronous engines thread-local without retaining any adapter invocation's source or cursor.
    [ThreadStatic]
    private static Func<string, Result<TokenList<FhirPathTokenKind>>>? _publishedTokenizer;

    [ThreadStatic]
    private static Func<string, Result<TokenList<FhirPathTokenKind>>>? _significantTokenizer;

    [ThreadStatic]
    private static IgnixaFhirPathParser? _publishedParser;

    private readonly string _text;
    private readonly List<Lexeme> _lexemes;
    private int _index;

    private PublishedFhirPathParser(string text, List<Lexeme> lexemes)
    {
        _text = text;
        _lexemes = lexemes;
    }

    private Lexeme Current => _lexemes[_index];

    private bool AtEnd => Current.Start == _text.Length;

    public static bool TryParse(string text, [NotNullWhen(true)] out IReadOnlyList<PathStep>? steps, [NotNullWhen(false)] out string? error)
    {
        var (parsed, refusal) = Run(text, 0, chunks: null, PublishedTokenizer());
        steps = refusal is null ? parsed : null;
        error = refusal;
        return refusal is null;
    }

    /// <summary>Parse the suffix after a mapping anchor, retaining each element and its qualifiers as one writer operation.</summary>
    public static IReadOnlyList<FhirPathChunk>? ParseChunks(string text, int start, out IReadOnlyList<PathStep> steps, out string? error) =>
        ParseChunks(text, start, PublishedTokenizer(), out steps, out error);

    /// <summary>
    /// <see cref="ParseChunks(string, int, out IReadOnlyList{PathStep}, out string?)"/> over the given tokenizer, called
    /// with the text from <paramref name="start"/>: at most once, and once more up to the offset of a failure it reports.
    /// </summary>
    internal static IReadOnlyList<FhirPathChunk>? ParseChunks(
        string text,
        int start,
        Func<string, Result<TokenList<FhirPathTokenKind>>> tokenize,
        out IReadOnlyList<PathStep> steps,
        out string? error)
    {
        List<FhirPathChunk> chunks = [];
        (var parsed, error) = Run(text, start, chunks, tokenize);
        steps = parsed;
        return error is null ? chunks : null;
    }

    public static IReadOnlyList<PathStep> ParsedPrefix(string text) => ParsedPrefix(text, out _);

    // Keep completed steps on a refusal so a malformed suffix does not hide a preceding resource Meta.
    public static IReadOnlyList<PathStep> ParsedPrefix(string text, out string? error)
    {
        (var steps, error) = Run(text, 0, chunks: null, PublishedTokenizer());
        return steps;
    }

    /// <summary>
    /// Parses <paramref name="text"/> as the writer resolves it: over the significant tokens, because the tokenizer that
    /// keeps trivia needs a delimiter between adjacent comments. The steps completed before a refusal are returned too.
    /// </summary>
    public static (IReadOnlyList<PathStep> Steps, string? Error) ParseForResolve(string text) =>
        CultureNeutral.Run(() =>
        {
            List<PathStep> steps = [];
            var error = text.Length == 0 ? null
                : new PublishedFhirPathParser(text, Lex(text, 0, TokenizePrefix(text, SignificantTokenizer()), restoreSpaces: true)).ParseSteps(steps, chunks: null);
            return (steps, error);
        });

    /// <summary>Returns the published tokenizer without trivia, reused on the calling thread.</summary>
    internal static Func<string, Result<TokenList<FhirPathTokenKind>>> SignificantTokenizer() =>
        _significantTokenizer ??= FhirPathTokenizer.Create().TryTokenize;

    /// <summary>
    /// Returns the published syntax tree of a whole text, or null when the published parser refuses it. The parser is
    /// recursive, so the caller bounds the text's nesting first and runs it under <see cref="CultureNeutral"/>.
    /// </summary>
    internal static Expression? TryParseExpression(string text)
    {
        var parser = _publishedParser ??= new IgnixaFhirPathParser(preserveTrivia: false);
        return parser.TryParse(text, out var tree, out _) ? tree : null;
    }

    // Include trivia so spaces are tokens the dialect can position.
    private static Func<string, Result<TokenList<FhirPathTokenKind>>> PublishedTokenizer() =>
        _publishedTokenizer ??= FhirPathTokenizer.CreateWithTrivia().TryTokenize;

    private static (List<PathStep> Steps, string? Error) Run(
        string text,
        int start,
        List<FhirPathChunk>? chunks,
        Func<string, Result<TokenList<FhirPathTokenKind>>> tokenize) =>
        CultureNeutral.Run(() =>
        {
            List<PathStep> steps = [];
            var error = text.Length == 0 ? null
                : new PublishedFhirPathParser(text, Lex(text, start, TokenizePrefix(text[start..], tokenize))).ParseSteps(steps, chunks);
            return (steps, error);
        });

    // At most one recovery pass, up to the offset that the published tokenizer first refused.
    private static TokenList<FhirPathTokenKind> TokenizePrefix(string source, Func<string, Result<TokenList<FhirPathTokenKind>>> tokenize)
    {
        var result = tokenize(source);
        if (!result.HasValue)
        {
            var offset = result.ErrorPosition.HasValue ? result.ErrorPosition.Absolute : -1;
            if (offset < 0 || offset >= source.Length)
            {
                throw new UnreachableException("The published tokenizer refused the text without an offset inside it.");
            }

            result = tokenize(source[..offset]);
            if (!result.HasValue)
            {
                throw new UnreachableException("The published tokenizer refused the text before the offset it reported.");
            }
        }

        return result.Value;
    }

    // The dialect's lexemes over the published tokens: contiguous from the start, then at most one lexeme without a
    // kind where the dialect stops agreeing with the tokens, and a final kindless lexeme at the end of the text.
    private static List<Lexeme> Lex(string text, int start, TokenList<FhirPathTokenKind> tokens, bool restoreSpaces = false)
    {
        List<Lexeme> lexemes = [];
        var position = start;
        foreach (var token in tokens)
        {
            var tokenStart = start + token.Span.Position.Absolute;
            var tokenEnd = tokenStart + token.Span.Length;
            if (restoreSpaces)
            {
                AddSpaces(tokenStart);
            }

            if (tokenStart != position)
            {
                break;
            }

            position = DialectEnd(text, token.Kind, tokenStart, tokenEnd);
            if (position > tokenStart)
            {
                lexemes.Add(new(token.Kind, tokenStart, position));
            }

            if (position != tokenEnd)
            {
                break;
            }
        }

        if (restoreSpaces)
        {
            AddSpaces(text.Length);
        }

        if (position < text.Length)
        {
            lexemes.Add(new(null, position, text.Length));
        }

        lexemes.Add(new(null, text.Length, text.Length));
        return lexemes;

        // The significant tokenizer hides trivia. Only ASCII spaces within those gaps belong to the writer;
        // comments and other whitespace still mark the exact point where the dialect refuses.
        void AddSpaces(int end)
        {
            var first = position;
            while (position < end && text[position] == ' ')
            {
                position++;
            }

            if (position != first)
            {
                lexemes.Add(new(FhirPathTokenKind.Whitespace, first, position));
            }
        }
    }

    // Where the dialect's spelling of a token of this kind ends: at most at the token's end.
    private static int DialectEnd(string text, FhirPathTokenKind kind, int start, int end)
    {
        var position = start;
        switch (kind)
        {
            case var name when IsName(name):
                if (char.IsAsciiLetter(text[position]))
                {
                    do
                    {
                        position++;
                    }
                    while (position < end && (char.IsAsciiLetterOrDigit(text[position]) || text[position] == '_'));
                }

                return position;
            case FhirPathTokenKind.Whitespace:
                while (position < end && text[position] == ' ')
                {
                    position++;
                }

                return position;
            case FhirPathTokenKind.IntegerLiteral:
                return Digits(text, position, end);
            case FhirPathTokenKind.DecimalLiteral:
                position = Digits(text, position, end);
                if (position == start || position == end || text[position] != '.')
                {
                    return position;
                }

                var fraction = Digits(text, position + 1, end);
                return fraction > position + 1 ? fraction : position;
            case FhirPathTokenKind.StringLiteral when text[start] == '\'':
                position++;
                while (position < end && text[position] != '\'')
                {
                    position += text[position] == '\\' ? 2 : 1;
                }

                return position < end ? position + 1 : start;
            case FhirPathTokenKind.StringLiteral:
                return start;
            default:
                return end;
        }

        static int Digits(string text, int position, int end)
        {
            while (position < end && char.IsAsciiDigit(text[position]))
            {
                position++;
            }

            return position;
        }
    }

    private static bool IsName(FhirPathTokenKind? kind) => kind is FhirPathTokenKind.Identifier
        or FhirPathTokenKind.As or FhirPathTokenKind.Is or FhirPathTokenKind.In or FhirPathTokenKind.Contains
        or FhirPathTokenKind.And or FhirPathTokenKind.Or or FhirPathTokenKind.Xor or FhirPathTokenKind.Implies
        or FhirPathTokenKind.Div or FhirPathTokenKind.Mod or FhirPathTokenKind.BooleanLiteral;

    // The grammar reserves the operator keywords and the boolean literals as names; as, is, in and contains only as a
    // type. Read from the dialect's spelling: a longer token cut to a name (`or` from `or\u0663`) keeps its token kind.
    private bool IsReserved(Lexeme name, bool typeName) =>
        _text.AsSpan(name.Start, name.End - name.Start) is "and" or "or" or "xor" or "implies" or "div" or "mod" or "true" or "false"
        || (typeName && _text.AsSpan(name.Start, name.End - name.Start) is "as" or "is" or "in" or "contains");

    private static string Reserved(int position) => $"the name at position {position} is a reserved FHIRPath keyword";

    // A node is read as the kind its visitor dispatch reports (several node classes derive from FunctionCall).
    private static bool Is<T>(Expression? expression, PublishedExpressionKind kind, [NotNullWhen(true)] out T? node)
        where T : Expression
    {
        node = expression is not null && PublishedExpressionClassifier.Classify(expression) == kind ? expression as T : null;
        return node is not null;
    }

    private static bool IsImplicitFocus(Expression? focus) => Is<ScopeExpression>(focus, PublishedExpressionKind.Scope, out var scope) && scope.ScopeName == "that";

    // The where() left side: a published Child chain over a root property, read without recursion.
    private List<string>? ReadElementPath(Expression expression, List<Lexeme> expected)
    {
        List<string> names = [];
        var node = expression;
        var index = expected.Count - 1;
        while (Is<ChildExpression>(node, PublishedExpressionKind.Child, out var child))
        {
            if (index <= 0 || !MatchesName(child.ChildName, expected[index--]))
            {
                return null;
            }

            names.Add(child.ChildName);
            node = child.Focus;
        }

        if (index != 0 || !Is<PropertyAccessExpression>(node, PublishedExpressionKind.PropertyAccess, out var root)
            || root.Focus is not null || !MatchesName(root.PropertyName, expected[0]))
        {
            return null;
        }

        names.Add(root.PropertyName);
        names.Reverse();
        return names;
    }

    private string? ParseSteps(List<PathStep> steps, List<FhirPathChunk>? chunks)
    {
        var chunkStart = Current.Start;
        string? element = null;
        var cast = false;
        while (true)
        {
            var start = Current.Start;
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
                chunks?.Add(new(element, _text[chunkStart..]));
                return null;
            }

            var dot = Current.Start;
            if (!TryTake(FhirPathTokenKind.Dot))
            {
                return Unsupported();
            }

            if (AtEnd)
            {
                return $"the path ends with '.' at position {dot}";
            }
        }
    }

    private string? ParseStep(List<PathStep> steps)
    {
        var name = Current;
        if (!TryTakeName())
        {
            return Unsupported();
        }

        if (!TryTake(FhirPathTokenKind.LeftParen))
        {
            if (IsReserved(name, typeName: false))
            {
                return Reserved(name.Start);
            }

            steps.Add(LowerElement(name, Current.Start));
            return null;
        }

        return _text[name.Start..name.End] switch
        {
            var function when function is "ofType" or "as" => ParseType(steps, name.Start, function),
            "where" => ParseWhere(steps, name.Start),
            _ => $"the function at position {name.Start} is not supported (only ofType, as and where are)",
        };
    }

    private string? ParseType(List<PathStep> steps, int start, string function)
    {
        var type = Current;
        var typeStart = type.Start;
        if (!TryTakeName())
        {
            return $"{function}() needs a type name at position {Current.Start}";
        }

        var qualified = _text.AsSpan(type.Start, type.End - type.Start) is "FHIR" && TryTake(FhirPathTokenKind.Dot);
        if (qualified)
        {
            type = Current;
            if (!TryTakeName())
            {
                return $"{function}() needs a type name at position {Current.Start}";
            }
        }

        if (!TryTake(FhirPathTokenKind.RightParen))
        {
            return $"{function}() takes a single type name; expected ')' at position {Current.Start}";
        }

        if (IsReserved(type, typeName: true))
        {
            return Reserved(type.Start);
        }

        steps.Add(LowerType(start, Current.Start, function, typeStart, type.End, qualified));
        return null;
    }

    private string? ParseWhere(List<PathStep> steps, int start)
    {
        SkipSpaces();
        List<Lexeme> path = [];
        do
        {
            var name = Current;
            if (!TryTakeName())
            {
                return $"where() needs an element path at position {Current.Start}";
            }

            path.Add(name);
        }
        while (TryTake(FhirPathTokenKind.Dot));

        SkipSpaces();
        if (!TryTake(FhirPathTokenKind.Equals))
        {
            return $"where() supports only path = 'literal'; expected '=' at position {Current.Start}";
        }

        SkipSpaces();
        var literalStart = Current.Start;
        if (!TryTakeLiteral(out var literal))
        {
            return LiteralRefusal(literalStart);
        }

        SkipSpaces();
        if (!TryTake(FhirPathTokenKind.RightParen))
        {
            return $"where() supports only path = 'literal'; expected ')' at position {Current.Start}";
        }

        var narrowing = WhereNarrowing(path, literalStart, literal);
        if (narrowing is not null)
        {
            return narrowing;
        }

        steps.Add(LowerWhere(start, Current.Start, path, literalStart, literal));
        return null;
    }

    // A string token, or an optional minus and a number token the dialect spells whole (not followed by '.' or by text
    // the tokens stop agreeing on, where the dialect's number rules decide instead).
    private bool TryTakeLiteral(out Lexeme literal)
    {
        literal = Current;
        if (TryTake(FhirPathTokenKind.StringLiteral))
        {
            return true;
        }

        var sign = _index;
        TryTake(FhirPathTokenKind.Minus);
        literal = Current;
        if (literal.Kind is FhirPathTokenKind.IntegerLiteral or FhirPathTokenKind.DecimalLiteral
            && _lexemes[_index + 1].Kind is not (null or FhirPathTokenKind.Dot))
        {
            _index++;
            return true;
        }

        _index = sign;
        return false;
    }

    private string? WhereNarrowing(List<Lexeme> path, int literalStart, Lexeme literal)
    {
        for (var i = 0; i < path.Count; i++)
        {
            if (i == MaxWherePathNames)
            {
                return $"where() has more than {MaxWherePathNames} names in its path at position {path[i].Start}";
            }

            if (IsReserved(path[i], typeName: false))
            {
                return Reserved(path[i].Start);
            }
        }

        var spelling = _text.AsSpan(literal.Start, literal.End - literal.Start);
        return literal.Kind switch
        {
            FhirPathTokenKind.StringLiteral => SurrogateEscape(literal.Start + 1, literal.End - 1),
            FhirPathTokenKind.IntegerLiteral when int.TryParse(spelling, NumberStyles.None, CultureInfo.InvariantCulture, out _) => null,
            FhirPathTokenKind.IntegerLiteral when literalStart != literal.Start && spelling.TrimStart('0') is "2147483648" =>
                $"where() compares with the 32-bit minimum integer, whose unsigned magnitude is not a FHIRPath integer literal, at position {literalStart}",
            FhirPathTokenKind.IntegerLiteral => $"where() compares with an integer outside the 32-bit range at position {literalStart}",
            _ when decimal.TryParse(spelling, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _) => null,
            _ => $"where() compares with a decimal outside the supported range at position {literalStart}",
        };
    }

    // The published parser refuses any escaped UTF-16 surrogate; the first one is reported, as a pair when it is a high
    // unit escaped immediately before an escaped low unit. The tokenizer has validated every escape in the span, so a
    // \u escape there always has its four hex digits.
    private string? SurrogateEscape(int start, int end)
    {
        for (var position = start; position < end; position++)
        {
            if (_text[position] != '\\' || _text[++position] != 'u')
            {
                continue;
            }

            var unit = Unit(position - 1);
            if (!char.IsSurrogate(unit))
            {
                position += 4;
                continue;
            }

            var next = position + 5;
            return char.IsHighSurrogate(unit) && next + 1 < end && _text[next] == '\\' && _text[next + 1] == 'u' && char.IsLowSurrogate(Unit(next))
                ? $"where() compares with a string that escapes a UTF-16 surrogate pair at position {position - 1}"
                : $"where() compares with a string that escapes a lone UTF-16 surrogate at position {position - 1}";
        }

        return null;

        char Unit(int escape) => (char)int.Parse(_text.AsSpan(escape + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
    }

    // Words a refused where() literal by the dialect's literal rules. Only reached when the tokens refuse it; those rules
    // accepting it instead would mean the two disagree, which the escape and number pins rule out.
    private string LiteralRefusal(int start)
    {
        var position = start;
        if (position < _text.Length && _text[position] == '\'')
        {
            position++;
            while (position < _text.Length && _text[position] != '\'')
            {
                if (_text[position] != '\\')
                {
                    position++;
                    continue;
                }

                var escape = position++;
                if (position == _text.Length)
                {
                    return $"the string literal ends inside an escape at position {escape}";
                }

                var escaped = _text[position++];
                if (escaped == 'u' && position + 4 <= _text.Length
                    && int.TryParse(_text.AsSpan(position, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _))
                {
                    position += 4;
                }
                else if (escaped is not ('\'' or '"' or '`' or '\\' or '/' or 'f' or 'n' or 'r' or 't'))
                {
                    return $"unsupported escape at position {escape}";
                }
            }

            if (position == _text.Length)
            {
                return $"the string literal is not terminated at position {start}";
            }

            position++;
        }
        else
        {
            position += position < _text.Length && _text[position] == '-' ? 1 : 0;
            var digits = SkipAsciiDigits(position);
            var number = digits > position;
            position = digits;
            if (number && position < _text.Length && _text[position] == '.')
            {
                position = SkipAsciiDigits(digits + 1);
                number = position > digits + 1;
            }

            if (!number)
            {
                return $"where() needs a single-quoted string or number at position {start}";
            }
        }

        while (position < _text.Length && _text[position] == ' ')
        {
            position++;
        }

        return position < _text.Length && _text[position] == ')'
            ? throw new UnreachableException($"the tokens refuse the where() literal at position {start} that the dialect accepts")
            : $"where() supports only path = 'literal'; expected ')' at position {position}";
    }

    private int SkipAsciiDigits(int position)
    {
        while (position < _text.Length && char.IsAsciiDigit(_text[position]))
        {
            position++;
        }

        return position;
    }

    private bool MatchesName(string actual, Lexeme name) => _text.AsSpan(name.Start, name.End - name.Start).SequenceEqual(actual);

    private PathStep LowerElement(Lexeme name, int end) =>
        Is<PropertyAccessExpression>(ReadStep(name.Start, end), PublishedExpressionKind.PropertyAccess, out var property)
            && property.Focus is null && MatchesName(property.PropertyName, name)
            ? PathStep.Element(property.PropertyName)
            : throw Mismatch(name.Start);

    private PathStep LowerType(int start, int end, string function, int typeStart, int typeEnd, bool qualified)
    {
        if (!Is<FunctionCallExpression>(ReadStep(start, end), PublishedExpressionKind.FunctionCall, out var call)
            || call.FunctionName != function
            || !IsImplicitFocus(call.Focus)
            || call.Arguments is not [var argument]
            || !Is<IdentifierExpression>(argument, PublishedExpressionKind.Identifier, out var identifier)
            || !_text.AsSpan(typeStart, typeEnd - typeStart).SequenceEqual(identifier.Name))
        {
            throw Mismatch(start);
        }

        return PathStep.Type(qualified ? identifier.Name[FhirNamespace.Length..] : identifier.Name);
    }

    private PathStep LowerWhere(int start, int end, List<Lexeme> path, int literalStart, Lexeme literal)
    {
        if (!Is<FunctionCallExpression>(ReadStep(start, end), PublishedExpressionKind.FunctionCall, out var call)
            || call.FunctionName != "where"
            || !IsImplicitFocus(call.Focus)
            || call.Arguments is not [var argument]
            || !Is<BinaryExpression>(argument, PublishedExpressionKind.Binary, out var comparison)
            || comparison.Operator != "="
            || ReadElementPath(comparison.Left, path) is not { } names)
        {
            throw Mismatch(start);
        }

        if (literal.Kind == FhirPathTokenKind.StringLiteral)
        {
            return Is<ConstantExpression>(comparison.Right, PublishedExpressionKind.Constant, out var text) && text.Value is string value
                ? PathStep.Where(names, value)
                : throw Mismatch(start);
        }

        // Use the tree's source spans only after they agree with the accepted sign and digit boundaries.
        var sign = Is<UnaryExpression>(comparison.Right, PublishedExpressionKind.Unary, out var negation) && negation.Operator == "-" ? negation : null;
        if (!Is<ConstantExpression>(sign is null ? comparison.Right : sign.Operand, PublishedExpressionKind.Constant, out var number)
            || number.Value is not (int or decimal)
            || number.Location is not { } digits
            || digits.RawPosition != literal.Start - start
            || digits.Length != literal.End - literal.Start
            || (sign is not null) != (literalStart != literal.Start)
            || (sign is not null && (sign.Location is not { Length: 1 } minus || minus.RawPosition != literalStart - start)))
        {
            throw Mismatch(start);
        }

        var from = sign?.Location?.RawPosition ?? digits.RawPosition;
        return PathStep.Where(names, _text[(start + from)..(start + digits.RawPosition + digits.Length)]);
    }

    private Expression? ReadStep(int start, int end) => TryParseExpression(_text[start..end]);

    private static UnreachableException Mismatch(int start) =>
        new($"the published FHIRPath parser does not read the matched step at position {start} as its shape");

    private bool TryTakeName()
    {
        if (!IsName(Current.Kind))
        {
            return false;
        }

        _index++;
        return true;
    }

    private bool TryTake(FhirPathTokenKind kind)
    {
        if (Current.Kind != kind)
        {
            return false;
        }

        _index++;
        return true;
    }

    // Only ASCII spaces, as the dialect allows: whitespace lexemes are cut to them.
    private void SkipSpaces()
    {
        while (TryTake(FhirPathTokenKind.Whitespace))
        {
        }
    }

    private string Unsupported() =>
        AtEnd ? $"the path ends unexpectedly at position {Current.Start}" : $"unsupported construct at position {Current.Start}";

    // A dialect lexeme: its token kind, or null where the dialect and the tokens stop agreeing (to the end of the text)
    // and for the empty lexeme at the end of the text.
    private readonly record struct Lexeme(FhirPathTokenKind? Kind, int Start, int End);
}
