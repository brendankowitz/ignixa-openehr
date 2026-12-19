// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Templates;
using Superpower;
using Superpower.Model;
using K = Ignixa.OpenEhr.Paths.ArchetypePathTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Paths.ArchetypePathTokenKind>;
using Match = Superpower.Parsers.Token;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// Predictive Superpower grammar for archetype paths, run by <see cref="ArchetypePath.Parse"/>. It replaced the legacy
/// hand-written parser with the same results, issue tuples and diagnostic precedence; <c>Paths.Tests/Oracle</c> pins
/// them to snapshots of that parser. Grammar:
/// <code>
/// path      = "/" | ["/"] steps
/// steps     = segment *("/" segment)
/// segment   = ".." | name *("[" group "]")
/// group     = position | term *(("and" term) | ("," quoted))    ; "," only after a node id
/// term      = node-id | "name/value" "=" quoted
/// </code>
/// Every production decides on the current token alone and never backtracks: once chosen it succeeds or throws the
/// path issue, so there is no <c>Try</c>. Steps, groups and terms are consumed by loops, not recursion; only the
/// <see cref="ArchetypePath.MaxLength"/> cap bounds them.
/// <para>
/// Precedence follows the legacy parser's reading order: each predicate is checked for conflicts as soon as it is
/// read, across the segment's groups, before the next separator; and a malformed quoted string is reported only
/// where a quoted string is expected.
/// </para>
/// </summary>
internal sealed class ArchetypePathGrammar
{
    private static readonly ArchetypePathTokenizer Tokenizer = new();
    private static readonly ImmutableArray<TokenListParser<K, Lexeme>> Terminals = [.. Enum.GetValues<K>().Select(kind => Match.EqualTo(kind))];
    private static readonly ArchetypePathGrammar Grammar = new();

    private readonly TokenListParser<K, ParsedPath> _path;
    private readonly TokenListParser<K, ArchetypePathPredicate> _firstTerm;
    private readonly TokenListParser<K, ArchetypePathPredicate> _laterTerm;
    private readonly TokenListParser<K, ArchetypePathPredicate> _commaName;
    private readonly TokenListParser<K, Literal> _nameValueTail;
    private readonly TokenListParser<K, GroupStep> _afterPosition;
    private readonly TokenListParser<K, GroupStep> _afterNodeId;
    private readonly TokenListParser<K, GroupStep> _afterName;

    private ArchetypePathGrammar()
    {
        _nameValueTail = Equal().IgnoreThen(QuotedLiteral("Expected a quoted name after '='."));
        _firstTerm = Term(first: true);
        _laterTerm = Term(first: false);
        _commaName = QuotedLiteral("Expected a quoted name after ','.")
            .Select(literal => (ArchetypePathPredicate)new NameValuePredicate(literal.Value, literal.Span));
        _afterPosition = Separator(afterPosition: true, nameMayFollow: false);
        _afterNodeId = Separator(afterPosition: false, nameMayFollow: true);
        _afterName = Separator(afterPosition: false, nameMayFollow: false);

        TokenListParser<K, ArchetypePathSegment> segment = Segment();
        _path =
            from isAbsolute in Terminal(K.Slash).Value(true).OptionalOrDefault(false)
            from segments in segment.AtLeastOnceDelimitedBy(Terminal(K.Slash))
            select new ParsedPath(isAbsolute, [.. segments]);
    }

    private enum GroupStep
    {
        Close,
        And,
        Name,
    }

    /// <summary>
    /// Parses <paramref name="text"/>, checking its length first, before any syntax. Every
    /// malformed-input outcome is a single issue; a successful path's <see cref="ArchetypePath.Text"/> is
    /// <paramref name="text"/> itself. The shared grammar captures no per-call source or parse state.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A production failed without a path issue, which only a defect in this grammar can cause. The message is fixed
    /// and repeats nothing from the text.
    /// </exception>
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

        if (text is ['/'])
        {
            return new ArchetypePathParseResult(new ArchetypePath(text, isAbsolute: true, []), []);
        }

        try
        {
            var result = Committed(Grammar._path, Tokenizer.Tokenize(text));
            if (!result.Remainder.IsAtEnd)
            {
                // Only a separator can follow a segment: its groups and a parent step's '[' are read by the segment.
                var extra = Current(result.Remainder);
                throw Abort(
                    ArchetypePathIssueKind.Syntax, $"Expected '/' or '[' but found '{FirstChar(extra)}'.", Unit(extra));
            }

            return new ArchetypePathParseResult(new ArchetypePath(text, result.Value.IsAbsolute, result.Value.Segments), []);
        }
        catch (PathAbortedException aborted)
        {
            // The token stream does not include whitespace skipped at the end of a predicate.
            var span = aborted.Span ?? new ArchetypePathSpan(text.Length - aborted.EndLength, aborted.EndLength);
            return Failure(Issue(aborted.Kind, aborted.Diagnostic, span));
        }
    }

    private static ArchetypePathParseResult Failure(ArchetypePathIssue issue) => new(null, [issue]);

    private static ArchetypePathIssue Issue(ArchetypePathIssueKind kind, DiagnosticText message, ArchetypePathSpan span) =>
        new(kind, DiagnosticBudget.Single(message), span);

    private static PathAbortedException Abort(ArchetypePathIssueKind kind, DiagnosticText message, ArchetypePathSpan? span) =>
        new(kind, message, span);

    private static TokenListParser<K, Lexeme> Terminal(K kind) => Terminals[(int)kind];

    // Select a single production from the current token.
    private static TokenListParser<K, T> Decide<T>(Func<TokenList<K>, TokenListParser<K, T>> choose) =>
        input => choose(input)(input);

    private static TokenListParser<K, T> Constant<T>(T value) => Superpower.Parse.Return<K, T>(value);

    // Productions throw rather than fail softly once chosen, so a soft failure here is a grammar defect.
    private static TokenListParserResult<K, T> Committed<T>(TokenListParser<K, T> parser, TokenList<K> input)
    {
        var result = parser(input);
        return result.HasValue ? result : throw new InvalidOperationException("The archetype path grammar failed without a path issue.");
    }

    private static Lexeme Current(TokenList<K> input) => input.IsAtEnd ? Lexeme.Empty : input.ConsumeToken().Value;

    private static bool IsAt(TokenList<K> input, K kind) => !input.IsAtEnd && input.ConsumeToken().Value.Kind == kind;

    private static ArchetypePathSpan SpanOf(Lexeme token) => new(token.Position.Absolute, token.Span.Length);

    // The legacy one-code-unit report at a token's first character.
    private static ArchetypePathSpan Unit(Lexeme token) => new(token.Position.Absolute, 1);

    private static char FirstChar(Lexeme token) => token.Span.Source![token.Position.Absolute];

    private static ReadOnlyMemory<char> Excerpt(Lexeme token) =>
        token.Span.Source.AsMemory(token.Position.Absolute, token.Span.Length);

    // At EOF there is no token span; Parse resolves the offset using the full source.
    private static ArchetypePathSpan? TokenAt(Lexeme token) =>
        !token.HasValue ? null : token.Kind == K.Word ? SpanOf(token) : Unit(token);

    private TokenListParser<K, ArchetypePathSegment> Segment()
    {
        var attribute = Attribute();
        return Decide(input =>
        {
            if (input.IsAtEnd)
            {
                // Only a separator ends the tokens before a segment, and in path mode it is the text's last code unit.
                throw new PathAbortedException(ArchetypePathIssueKind.Syntax, "A path cannot end with '/'.", span: null, endLength: 1);
            }

            var token = Current(input);
            return token.Kind switch
            {
                K.Name => attribute,
                K.Parent => Parent(token, input),
                K.Slash => throw Abort(
                    ArchetypePathIssueKind.Unsupported, "The descendant step '//' is not supported.", new ArchetypePathSpan(token.Position.Absolute - 1, 2)),
                _ when FirstChar(token) == '.' => throw Abort(ArchetypePathIssueKind.Syntax, "Expected an attribute name or '..'.", Unit(token)),
                _ => throw Abort(ArchetypePathIssueKind.Syntax, $"Expected an attribute name but found '{FirstChar(token)}'.", Unit(token)),
            };
        });
    }

    private static TokenListParser<K, ArchetypePathSegment> Parent(Lexeme dots, TokenList<K> input)
    {
        var next = Current(input.ConsumeToken().Remainder);
        return next.HasValue && next.Kind == K.LeftBracket
            ? throw Abort(ArchetypePathIssueKind.Syntax, "The parent step '..' cannot have predicates.", Unit(next))
            : Terminal(K.Parent).Value(new ArchetypePathSegment(attribute: null, [], SpanOf(dots)));
    }

    // name *("[" group "]"). One flat loop reads every group and term, admitting each predicate as soon as it is read.
    private TokenListParser<K, ArchetypePathSegment> Attribute() => input =>
    {
        var name = Committed(Terminal(K.Name), input);
        var start = name.Value.Position.Absolute;
        var end = start + name.Value.Span.Length;
        var remaining = name.Remainder;
        var predicates = new List<ArchetypePathPredicate>();
        while (IsAt(remaining, K.LeftBracket))
        {
            var open = Current(remaining);
            remaining = remaining.ConsumeToken().Remainder;
            InsideGroup(remaining, open);
            if (IsAt(remaining, K.RightBracket))
            {
                var close = Current(remaining).Position.Absolute;
                throw Abort(ArchetypePathIssueKind.Syntax, "A predicate cannot be empty.", new ArchetypePathSpan(open.Position.Absolute, close - open.Position.Absolute + 1));
            }

            var term = Committed(_firstTerm, remaining);
            while (true)
            {
                Admit(predicates, term.Value);
                remaining = term.Remainder;
                InsideGroup(remaining, open);
                var separator = Current(remaining);
                var step = Committed(SeparatorAfter(term.Value), remaining);
                remaining = step.Remainder;
                if (step.Value == GroupStep.Close)
                {
                    end = separator.Position.Absolute + 1;
                    break;
                }

                InsideGroup(remaining, open);
                term = Committed(step.Value == GroupStep.And ? _laterTerm : _commaName, remaining);
            }
        }

        var segment = new ArchetypePathSegment(name.Value.ToStringValue(), [.. predicates], new ArchetypePathSpan(start, end - start));
        return TokenListParserResult.Value(segment, input, remaining);
    };

    private static void InsideGroup(TokenList<K> input, Lexeme open)
    {
        if (input.IsAtEnd)
        {
            throw Abort(
                ArchetypePathIssueKind.Syntax, $"Missing ']' for the '[' at offset {open.Position.Absolute}.", Unit(open));
        }
    }

    private TokenListParser<K, GroupStep> SeparatorAfter(ArchetypePathPredicate term) => term switch
    {
        PositionPredicate => _afterPosition,
        NodeIdPredicate => _afterNodeId,
        _ => _afterName,
    };

    // After a term: ']' closes the group, ',' adds a shorthand name to a node id, and 'and' starts the next term.
    // A position admits only ']', and that is checked before anything else.
    private static TokenListParser<K, GroupStep> Separator(bool afterPosition, bool nameMayFollow) => Decide(input =>
    {
        var token = Current(input);
        if (afterPosition && token.Kind != K.RightBracket)
        {
            throw Abort(ArchetypePathIssueKind.Conflict, "A position must be alone in its brackets.", TokenAt(token));
        }

        switch (token.Kind)
        {
            case K.RightBracket:
                return Terminal(K.RightBracket).Value(GroupStep.Close);
            case K.Comma when nameMayFollow:
                return Terminal(K.Comma).Value(GroupStep.Name);
            case K.Comma:
                throw Abort(ArchetypePathIssueKind.Syntax, "',' can only follow a node id, as in [at0001,'name'].", Unit(token));
            case K.Operator:
                throw Abort(ArchetypePathIssueKind.Unsupported, "Comparisons are supported only as name/value='...'.", SpanOf(token));
            case K.Word when token.Span.EqualsValueIgnoreCase("and"):
                return Terminal(K.Word).Value(GroupStep.And);
            case K.Word when token.Span.EqualsValueIgnoreCase("or"):
                throw Abort(ArchetypePathIssueKind.Unsupported, "'or' is not supported; predicates combine only with 'and'.", SpanOf(token));
            default:
                throw Abort(ArchetypePathIssueKind.Syntax, "Expected ']', ',' or 'and'.", TokenAt(token));
        }
    });

    private TokenListParser<K, ArchetypePathPredicate> Term(bool first) => Decide(input =>
    {
        var token = Current(input);
        return token.Kind switch
        {
            K.Word => Terminal(K.Word).Then(word => WordTerm(word, first)),
            K.Quoted => throw Abort(
                ArchetypePathIssueKind.Syntax, "A quoted name must follow a node id and ',', or be written name/value='...'.", SpanOf(token)),
            K.BadEscape or K.Unterminated => throw QuoteAbort(token),
            _ => throw Abort(ArchetypePathIssueKind.Syntax, $"Expected a predicate but found '{FirstChar(token)}'.", Unit(token)),
        };
    });

    // A word read as a term, after it was consumed. Only name/value reads further tokens.
    private TokenListParser<K, ArchetypePathPredicate> WordTerm(Lexeme word, bool first)
    {
        var span = SpanOf(word);
        var text = word.Span.Source.AsSpan(span.Start, span.Length);
        if (IsAsciiDigits(text))
        {
            if (!first)
            {
                throw Abort(ArchetypePathIssueKind.Conflict, "A position must be alone in its brackets.", span);
            }

            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var position) && position >= 1
                ? Constant<ArchetypePathPredicate>(new PositionPredicate(position, span))
                : throw Abort(ArchetypePathIssueKind.Syntax, $"A position must be an integer from 1 to {int.MaxValue}.", span);
        }

        if (text.Equals("name/value", StringComparison.Ordinal))
        {
            return _nameValueTail.Select(literal =>
                (ArchetypePathPredicate)new NameValuePredicate(literal.Value, new ArchetypePathSpan(span.Start, literal.Span.End - span.Start)));
        }

        if (ArchetypePathSyntax.IsNodeId(text))
        {
            return Constant<ArchetypePathPredicate>(new NodeIdPredicate(text.ToString(), span));
        }

        if (text[0] == '$')
        {
            throw Abort(ArchetypePathIssueKind.Unsupported, "Parameters are not supported.", span);
        }

        if (text.Contains('/'))
        {
            throw Abort(ArchetypePathIssueKind.Unsupported, "Only name/value='...' is supported as a path predicate.", span);
        }

        if (text.Equals("or", StringComparison.OrdinalIgnoreCase) || text.Equals("not", StringComparison.OrdinalIgnoreCase))
        {
            throw Abort(ArchetypePathIssueKind.Unsupported, $"'{Excerpt(word)}' is not supported; predicates combine only with 'and'.", span);
        }

        throw Abort(
            ArchetypePathIssueKind.Syntax, $"'{Excerpt(word)}' is not a node id, an archetype id, name/value='...' or a position.", span);
    }

    // The '=' after name/value; the end of the text is reported there, not as a missing ']'.
    private static TokenListParser<K, Lexeme> Equal() => Decide(input =>
    {
        var token = Current(input);
        if (token.HasValue && token.Kind == K.Operator)
        {
            return token.Span.EqualsValue("=")
                ? Terminal(K.Operator)
                : throw Abort(ArchetypePathIssueKind.Unsupported, $"'{Excerpt(token)}' is not supported; name/value supports only '='.", SpanOf(token));
        }

        throw Abort(ArchetypePathIssueKind.Syntax, "Expected '=' after name/value.", TokenAt(token));
    });

    // A quoted string where one is expected: the only place a malformed one is reported.
    private static TokenListParser<K, Literal> QuotedLiteral(string expected) => Decide(input =>
    {
        var token = Current(input);
        if (token.HasValue && token.Kind == K.Quoted)
        {
            return Terminal(K.Quoted).Select(quoted => new Literal(Unquote(quoted), SpanOf(quoted)));
        }

        throw token.HasValue && token.Kind is (K.BadEscape or K.Unterminated)
            ? QuoteAbort(token)
            : Abort(ArchetypePathIssueKind.Syntax, DiagnosticText.FromProse(expected), TokenAt(token));
    });

    private static PathAbortedException QuoteAbort(Lexeme token)
    {
        var span = SpanOf(token);
        if (token.Kind == K.Unterminated)
        {
            return Abort(ArchetypePathIssueKind.Syntax, "Unterminated quoted string.", span);
        }

        var escaped = token.Span.Source![span.End - 1];
        return Abort(
            ArchetypePathIssueKind.Syntax,
            $"Unsupported escape '\\{escaped}'; only \\', \\\" and \\\\ are allowed.",
            new ArchetypePathSpan(span.End - 2, 2));
    }

    private static void Admit(List<ArchetypePathPredicate> predicates, ArchetypePathPredicate predicate)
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
                throw Abort(ArchetypePathIssueKind.Conflict, DiagnosticText.FromProse(conflict), predicate.Span);
            }
        }

        predicates.Add(predicate);
    }

    // The tokenizer admitted only \', \" and \\ escapes.
    private static string Unquote(Lexeme quoted)
    {
        var body = quoted.Span.Source.AsSpan(quoted.Position.Absolute + 1, quoted.Span.Length - 2);
        var value = new StringBuilder(body.Length);
        for (var i = 0; i < body.Length; i++)
        {
            value.Append(body[i] == '\\' ? body[++i] : body[i]);
        }

        return value.ToString();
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

    private readonly record struct Literal(string Value, ArchetypePathSpan Span);

    private readonly record struct ParsedPath(bool IsAbsolute, ImmutableArray<ArchetypePathSegment> Segments);

    /// <summary>
    /// Unwinds the grammar at the first issue. Thrown and caught only within <see cref="Parse"/>. Its message is fixed:
    /// the issue's message can quote the input, and first-chance observers see every exception's message.
    /// </summary>
    [SuppressMessage("Design", "CA1064:Exceptions should be public", Justification = "Internal unwinding signal; always caught inside ArchetypePathGrammar.Parse and returned as the result's issue.")]
    private sealed class PathAbortedException(
        ArchetypePathIssueKind kind,
        DiagnosticText diagnostic,
        ArchetypePathSpan? span,
        int endLength = 0) : Exception("The archetype path grammar stopped at its first issue.")
    {
        public ArchetypePathIssueKind Kind { get; } = kind;

        public DiagnosticText Diagnostic { get; } = diagnostic;

        public ArchetypePathSpan? Span { get; } = span;

        // When Span is absent, mark this many code units ending at the source's EOF.
        public int EndLength { get; } = endLength;
    }
}
