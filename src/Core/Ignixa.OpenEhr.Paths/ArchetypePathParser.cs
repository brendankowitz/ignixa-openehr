// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// A single forward pass over the input that stops at the first error. Grammar:
/// <code>
/// path      = "/" | ["/"] segment *("/" segment)
/// segment   = ".." | name *("[" group "]")
/// name      = (ALPHA | "_") *(ALPHA | DIGIT | "_")
/// group     = position | term *(("and" term) | ("," quoted))    ; "," only after a node id
/// term      = node-id | "name/value" "=" quoted
/// position  = 1*DIGIT                                           ; one-based, alone in its group
/// quoted    = "'" ... "'" | '"' ... '"'                         ; escapes \' \" \\
/// </code>
/// Whitespace is allowed only between the tokens of a group. <c>and</c> is case-insensitive.
/// </summary>
internal sealed class ArchetypePathParser
{
    private readonly string _text;
    private int _offset;
    private ArchetypePathIssue? _issue;

    private ArchetypePathParser(string text)
    {
        _text = text;
    }

    private bool AtEnd => _offset >= _text.Length;

    private char Current => _text[_offset];

    public static ArchetypePathParseResult Parse(string text)
    {
        if (text.Length > ArchetypePath.MaxLength)
        {
            return Failure(Issue(
                ArchetypePathIssueKind.LimitExceeded,
                $"A path can be at most {ArchetypePath.MaxLength} characters long.",
                new ArchetypePathSpan(ArchetypePath.MaxLength, text.Length - ArchetypePath.MaxLength)));
        }

        if (text.Length == 0)
        {
            return Failure(Issue(ArchetypePathIssueKind.Syntax, "A path cannot be empty.", new ArchetypePathSpan(0, 0)));
        }

        var parser = new ArchetypePathParser(text);
        return parser.ParsePath() is { } path ? new ArchetypePathParseResult(path, []) : Failure(parser._issue!);
    }

    private static ArchetypePathParseResult Failure(ArchetypePathIssue issue) => new(null, [issue]);

    private static bool IsWordChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or ':' or '-' or '%' or '/' or '$';

    private static bool IsOperatorChar(char c) => c is '=' or '!' or '<' or '>';

    private ArchetypePath? ParsePath()
    {
        var isAbsolute = _text[0] == '/';
        if (isAbsolute)
        {
            if (_text.Length == 1)
            {
                return new ArchetypePath(_text, isAbsolute: true, []);
            }

            _offset = 1;
        }

        var segments = ImmutableArray.CreateBuilder<ArchetypePathSegment>();
        while (true)
        {
            if (ParseSegment() is not { } segment)
            {
                return null;
            }

            segments.Add(segment);
            if (AtEnd)
            {
                return new ArchetypePath(_text, isAbsolute, segments.ToImmutable());
            }

            if (Current != '/')
            {
                return Fail<ArchetypePath>(ArchetypePathIssueKind.Syntax, $"Expected '/' or '[' but found '{Current}'.", new ArchetypePathSpan(_offset, 1));
            }

            _offset++;
        }
    }

    private ArchetypePathSegment? ParseSegment()
    {
        var start = _offset;
        if (AtEnd)
        {
            return Fail<ArchetypePathSegment>(ArchetypePathIssueKind.Syntax, "A path cannot end with '/'.", new ArchetypePathSpan(_offset - 1, 1));
        }

        if (Current == '/')
        {
            return Fail<ArchetypePathSegment>(ArchetypePathIssueKind.Unsupported, "The descendant step '//' is not supported.", new ArchetypePathSpan(_offset - 1, 2));
        }

        if (Current == '.')
        {
            if (_text.AsSpan(_offset).StartsWith("..", StringComparison.Ordinal)
                && (_offset + 2 == _text.Length || _text[_offset + 2] is '/' or '['))
            {
                _offset += 2;
                return !AtEnd && Current == '['
                    ? Fail<ArchetypePathSegment>(ArchetypePathIssueKind.Syntax, "The parent step '..' cannot have predicates.", new ArchetypePathSpan(_offset, 1))
                    : new ArchetypePathSegment(attribute: null, [], new ArchetypePathSpan(start, 2));
            }

            return Fail<ArchetypePathSegment>(ArchetypePathIssueKind.Syntax, "Expected an attribute name or '..'.", new ArchetypePathSpan(_offset, 1));
        }

        if (!(char.IsAsciiLetter(Current) || Current == '_'))
        {
            return Fail<ArchetypePathSegment>(ArchetypePathIssueKind.Syntax, $"Expected an attribute name but found '{Current}'.", new ArchetypePathSpan(_offset, 1));
        }

        while (!AtEnd && (char.IsAsciiLetterOrDigit(Current) || Current == '_'))
        {
            _offset++;
        }

        var attribute = _text[start.._offset];
        var predicates = new List<ArchetypePathPredicate>();
        while (!AtEnd && Current == '[')
        {
            if (!ParseGroup(predicates))
            {
                return null;
            }
        }

        return new ArchetypePathSegment(attribute, [.. predicates], new ArchetypePathSpan(start, _offset - start));
    }

    /// <summary>Parses one bracketed group, from <c>[</c> through <c>]</c>, appending its predicates.</summary>
    private bool ParseGroup(List<ArchetypePathPredicate> predicates)
    {
        var open = _offset;
        _offset++;
        var first = true;
        while (true)
        {
            SkipWhitespace();
            if (AtEnd)
            {
                return MissingBracket(open);
            }

            if (first && Current == ']')
            {
                return Fail(ArchetypePathIssueKind.Syntax, "A predicate cannot be empty.", new ArchetypePathSpan(open, _offset - open + 1));
            }

            var term = ParseTerm(first);
            if (term is null || !Add(predicates, term))
            {
                return false;
            }

            first = false;

            // Separators after a term: ']' closes the group, ',' adds a shorthand name to a node id, and 'and'
            // starts the next term.
            while (true)
            {
                SkipWhitespace();
                if (AtEnd)
                {
                    return MissingBracket(open);
                }

                if (term is PositionPredicate && Current != ']')
                {
                    return Fail(ArchetypePathIssueKind.Conflict, "A position must be alone in its brackets.", TokenAt(_offset));
                }

                if (Current == ']')
                {
                    _offset++;
                    return true;
                }

                if (Current == ',')
                {
                    if (term is not NodeIdPredicate)
                    {
                        return Fail(ArchetypePathIssueKind.Syntax, "',' can only follow a node id, as in [at0001,'name'].", new ArchetypePathSpan(_offset, 1));
                    }

                    _offset++;
                    SkipWhitespace();
                    if (AtEnd)
                    {
                        return MissingBracket(open);
                    }

                    if (Current is not ('\'' or '"'))
                    {
                        return Fail(ArchetypePathIssueKind.Syntax, "Expected a quoted name after ','.", TokenAt(_offset));
                    }

                    if (ReadQuoted() is not { } literal)
                    {
                        return false;
                    }

                    term = new NameValuePredicate(literal.Value, literal.Span);
                    if (!Add(predicates, term))
                    {
                        return false;
                    }

                    continue;
                }

                if (IsOperatorChar(Current))
                {
                    return Fail(ArchetypePathIssueKind.Unsupported, "Comparisons are supported only as name/value='...'.", OperatorAt(_offset));
                }

                var word = TokenAt(_offset);
                var text = _text.AsSpan(word.Start, word.Length);
                if (text.Equals("and", StringComparison.OrdinalIgnoreCase))
                {
                    _offset = word.End;
                    break;
                }

                if (text.Equals("or", StringComparison.OrdinalIgnoreCase))
                {
                    return Fail(ArchetypePathIssueKind.Unsupported, "'or' is not supported; predicates combine only with 'and'.", word);
                }

                return Fail(ArchetypePathIssueKind.Syntax, "Expected ']', ',' or 'and'.", word);
            }
        }
    }

    private ArchetypePathPredicate? ParseTerm(bool first)
    {
        var start = _offset;
        if (Current is '\'' or '"')
        {
            return ReadQuoted() is { } literal
                ? Fail<ArchetypePathPredicate>(ArchetypePathIssueKind.Syntax, "A quoted name must follow a node id and ',', or be written name/value='...'.", literal.Span)
                : null;
        }

        var word = TokenAt(start);
        var text = _text.AsSpan(word.Start, word.Length);
        if (!IsWordChar(Current))
        {
            return Fail<ArchetypePathPredicate>(ArchetypePathIssueKind.Syntax, $"Expected a predicate but found '{Current}'.", word);
        }

        _offset = word.End;
        if (IsAsciiDigits(text))
        {
            if (!first)
            {
                return Fail<ArchetypePathPredicate>(ArchetypePathIssueKind.Conflict, "A position must be alone in its brackets.", word);
            }

            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var position) && position >= 1
                ? new PositionPredicate(position, word)
                : Fail<ArchetypePathPredicate>(ArchetypePathIssueKind.Syntax, $"A position must be an integer from 1 to {int.MaxValue}.", word);
        }

        if (text.Equals("name/value", StringComparison.Ordinal))
        {
            return ParseNameValue(start);
        }

        if (ArchetypePathSyntax.IsNodeId(text))
        {
            return new NodeIdPredicate(text.ToString(), word);
        }

        if (text[0] == '$')
        {
            return Fail<ArchetypePathPredicate>(ArchetypePathIssueKind.Unsupported, "Parameters are not supported.", word);
        }

        if (text.Contains('/'))
        {
            return Fail<ArchetypePathPredicate>(ArchetypePathIssueKind.Unsupported, "Only name/value='...' is supported as a path predicate.", word);
        }

        if (text.Equals("or", StringComparison.OrdinalIgnoreCase) || text.Equals("not", StringComparison.OrdinalIgnoreCase))
        {
            return Fail<ArchetypePathPredicate>(ArchetypePathIssueKind.Unsupported, $"'{_text.AsMemory(word.Start, word.Length)}' is not supported; predicates combine only with 'and'.", word);
        }

        return Fail<ArchetypePathPredicate>(
            ArchetypePathIssueKind.Syntax,
            $"'{_text.AsMemory(word.Start, word.Length)}' is not a node id, an archetype id, name/value='...' or a position.",
            word);
    }

    /// <summary>Parses <c>= 'text'</c> after <c>name/value</c>, which starts at <paramref name="start"/>.</summary>
    private NameValuePredicate? ParseNameValue(int start)
    {
        SkipWhitespace();
        var op = OperatorAt(_offset);
        if (op.Length == 0)
        {
            return Fail<NameValuePredicate>(ArchetypePathIssueKind.Syntax, "Expected '=' after name/value.", TokenAt(_offset));
        }

        if (op.Length != 1 || _text[op.Start] != '=')
        {
            return Fail<NameValuePredicate>(ArchetypePathIssueKind.Unsupported, $"'{_text.AsMemory(op.Start, op.Length)}' is not supported; name/value supports only '='.", op);
        }

        _offset = op.End;
        SkipWhitespace();
        if (AtEnd || Current is not ('\'' or '"'))
        {
            return Fail<NameValuePredicate>(ArchetypePathIssueKind.Syntax, "Expected a quoted name after '='.", TokenAt(_offset));
        }

        return ReadQuoted() is { } literal
            ? new NameValuePredicate(literal.Value, new ArchetypePathSpan(start, literal.Span.End - start))
            : null;
    }

    /// <summary>Reads a quoted string starting at the current quote. <c>\'</c>, <c>\"</c> and <c>\\</c> are unescaped.</summary>
    private Literal? ReadQuoted()
    {
        var start = _offset;
        var quote = Current;
        _offset++;
        var value = new StringBuilder();
        while (!AtEnd)
        {
            var c = Current;
            if (c == quote)
            {
                _offset++;
                return new Literal(value.ToString(), new ArchetypePathSpan(start, _offset - start));
            }

            if (c == '\\')
            {
                if (_offset + 1 == _text.Length)
                {
                    break;
                }

                var escaped = _text[_offset + 1];
                if (escaped is not ('\'' or '"' or '\\'))
                {
                    _issue = Issue(
                        ArchetypePathIssueKind.Syntax,
                        $"Unsupported escape '\\{escaped}'; only \\', \\\" and \\\\ are allowed.",
                        new ArchetypePathSpan(_offset, 2));
                    return null;
                }

                value.Append(escaped);
                _offset += 2;
                continue;
            }

            value.Append(c);
            _offset++;
        }

        _issue = Issue(ArchetypePathIssueKind.Syntax, "Unterminated quoted string.", new ArchetypePathSpan(start, _text.Length - start));
        return null;
    }

    private bool Add(List<ArchetypePathPredicate> predicates, ArchetypePathPredicate predicate)
    {
        foreach (var existing in predicates)
        {
            var conflict = (existing, predicate) switch
            {
                (PositionPredicate, PositionPredicate) => "A segment can have only one position.",
                (PositionPredicate, _) => "A position must be the segment's last predicate.",
                (NodeIdPredicate, NodeIdPredicate) => "A segment can have only one node id.",
                (NameValuePredicate, NameValuePredicate) => "A segment can have only one name/value.",
                _ => null,
            };

            if (conflict is not null)
            {
                return Fail(ArchetypePathIssueKind.Conflict, DiagnosticText.FromProse(conflict), predicate.Span);
            }
        }

        predicates.Add(predicate);
        return true;
    }

    private bool MissingBracket(int open) =>
        Fail(ArchetypePathIssueKind.Syntax, $"Missing ']' for the '[' at offset {open}.", new ArchetypePathSpan(open, 1));

    private void SkipWhitespace()
    {
        while (!AtEnd && char.IsWhiteSpace(Current))
        {
            _offset++;
        }
    }

    /// <summary>The run of word characters at <paramref name="offset"/>, or the single character there if it is not one.</summary>
    private ArchetypePathSpan TokenAt(int offset)
    {
        var end = offset;
        while (end < _text.Length && IsWordChar(_text[end]))
        {
            end++;
        }

        return new ArchetypePathSpan(offset, end > offset ? end - offset : Math.Min(1, _text.Length - offset));
    }

    private ArchetypePathSpan OperatorAt(int offset)
    {
        var end = offset;
        while (end < _text.Length && IsOperatorChar(_text[end]))
        {
            end++;
        }

        return new ArchetypePathSpan(offset, end - offset);
    }

    private static bool IsAsciiDigits(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static ArchetypePathIssue Issue(ArchetypePathIssueKind kind, DiagnosticText message, ArchetypePathSpan span) =>
        new(kind, DiagnosticBudget.Single(message), span);

    private bool Fail(ArchetypePathIssueKind kind, DiagnosticText message, ArchetypePathSpan span)
    {
        _issue = Issue(kind, message, span);
        return false;
    }

    private T? Fail<T>(ArchetypePathIssueKind kind, DiagnosticText message, ArchetypePathSpan span)
        where T : class
    {
        _issue = Issue(kind, message, span);
        return null;
    }

    private readonly record struct Literal(string Value, ArchetypePathSpan Span);
}
