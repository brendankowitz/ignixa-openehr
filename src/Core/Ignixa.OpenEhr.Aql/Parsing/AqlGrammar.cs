// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.Aql.Ast;
using Superpower;
using Superpower.Model;
using K = Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind>;
using Match = Superpower.Parsers.Token;

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// Predictive token grammar for the supported AQL 1.1 subset, written from the specification prose.
/// Only a missing introductory token can fail softly (optional clauses and separators). After commitment,
/// failures carry an AQL issue, never a Superpower expectation or a retry of a different production.
/// Depth is passed down the recursive edges, not accumulated across siblings.
/// </summary>
internal sealed partial class AqlGrammar
{
    // Only context-free terminals are shared. Productions that can report end-of-input capture
    // this query's position, and are reused across its flat lists rather than rebuilt per item.
    private static readonly TokenListParser<K, Lexeme>[] Terminals =
        Enum.GetValues<K>().Select(kind => Checked(Match.EqualTo(kind))).ToArray();
    private static readonly FrozenDictionary<string, TokenListParser<K, Lexeme>> Keywords =
        AqlSyntax.ReservedWords.ToFrozenDictionary(word => word, word => Checked(Match.EqualToValueIgnoreCase(K.Identifier, word)));
    private static readonly TokenListParser<K, Lexeme> Comma = Kind(K.Comma);
    private static readonly TokenListParser<K, Lexeme> Slash = Kind(K.Slash);
    private static readonly TokenListParser<K, Lexeme> NegativeNumber = Kind(K.Minus).IgnoreThen(Kind(K.Number));
    private static readonly TokenListParser<K, AqlPredicate?> NoPredicate = Constant<AqlPredicate?>(null);

    private readonly AqlPosition _end;
    private readonly Action _ensureStack;
    private readonly TokenListParser<K, AqlOperand> _value;
    private readonly TokenListParser<K, AqlIdentifiedPath> _identifiedPath;
    private readonly TokenListParser<K, AqlOperand> _pathOperand;

    private AqlGrammar(AqlPosition end, Action ensureStack)
    {
        _end = end;
        _ensureStack = ensureStack;
        _value = ReadValue;
        _identifiedPath = IdentifiedPath();
        _pathOperand = _identifiedPath.Select(path => (AqlOperand)path);
    }

    /// <summary>Parses <paramref name="text"/> with the runtime's stack check, <see cref="RuntimeHelpers.EnsureSufficientExecutionStack"/>.</summary>
    /// <inheritdoc cref="Parse(string, Action)" path="/exception"/>
    public static AqlParseResult Parse(string text) => Parse(text, RuntimeHelpers.EnsureSufficientExecutionStack);

    /// <summary>
    /// Parses <paramref name="text"/>, already known to be non-null and within the length limit
    /// (<see cref="AqlParser.Parse"/> owns that boundary). Every malformed-input outcome is an AQL issue.
    /// <paramref name="ensureStack"/> runs on each entry to a nesting level and signals too little stack by throwing
    /// <see cref="InsufficientExecutionStackException"/>, which becomes a <see cref="AqlIssueKind.LimitExceeded"/> issue.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The grammar failed softly, which only a defect in this grammar can cause. It is not reported as a
    /// syntax issue about the user's text, and it is not converted into a result. Its message is fixed and
    /// repeats nothing from the text.
    /// </exception>
    internal static AqlParseResult Parse(string text, Action ensureStack)
    {
        var tokenizer = new AqlTokenizer();
        TokenList<K> tokens = tokenizer.Tokenize(text);
        var grammar = new AqlGrammar(tokenizer.EndPosition, ensureStack);
        try
        {
            CheckCurrent(tokens);
            TokenListParserResult<K, AqlQuery> result = grammar.Query()(tokens);
            if (!result.HasValue)
            {
                // Fixed text: a defect report must not carry query text (tokens or the parser's expectation fragment).
                throw new InvalidOperationException("The AQL grammar failed without an AQL issue.");
            }

            if (!result.Remainder.IsAtEnd)
            {
                Lexeme extra = Current(result.Remainder);
                throw grammar.Syntax($"Unexpected {Describe(extra)}; expected end of query.", extra);
            }

            ImmutableArray<AqlIssue> issues = AqlSemantics.Check(result.Value);
            return new AqlParseResult(issues.IsEmpty ? result.Value : null, issues);
        }
        catch (ParseAbortedException aborted)
        {
            return new AqlParseResult(null, [aborted.Issue]);
        }
    }

    private TokenListParser<K, AqlQuery> Query() =>
        from selection in Selection()
        from root in Required(Word("FROM"), "FROM").IgnoreThen(Containment(0)).Select(SingleRoot)
        from condition in Word("WHERE").IgnoreThen(Condition(0)).AsNullable().OptionalOrDefault()
        from ordering in Ordering()
        from window in Window(selection.Top is not null)
        select new AqlQuery(selection, root, condition, ordering, window.Limit, window.Offset, selection.Position);

    private static Lexeme Current(TokenList<K> input) => input.IsAtEnd ? Lexeme.Empty : input.ConsumeToken().Value;

    // Peek never validates: e.g. a bad token following a minus is described by the number production.
    private static Lexeme Peek(TokenList<K> input) => Current(input.ConsumeToken().Remainder);

    private static bool Is(Lexeme token, string word) => token.Kind == K.Identifier && token.Span.EqualsValueIgnoreCase(word);

    private static bool IsCall(TokenList<K> input) => Current(input).Kind == K.Identifier && Peek(input).Kind == K.LeftParen;

    private static bool IsScientificNumber(Lexeme token) => token.Kind == K.Number
        && AqlNumberLiteral.HasExponent(token.Span.Source.AsSpan(token.Span.Position.Absolute, token.Span.Length));

    private static string Describe(Lexeme token) => token.Kind switch
    {
        K.End => "end of query",
        K.String => "a string",
        K.Number when IsScientificNumber(token) => "a scientific number",
        _ when AqlTokenizer.IsInvalid(token.Kind) => $"'{AqlTokenizer.InvalidMessage(token)}'",
        _ => $"'{token.ToStringValue()}'",
    };

    private AqlPosition At(Lexeme token) =>
        token.HasValue ? new AqlPosition(token.Position.Line, token.Position.Column) : _end;

    private ParseAbortedException Syntax(string message, Lexeme token) =>
        new(new AqlIssue(AqlIssueKind.Syntax, message, At(token)));

    private static ParseAbortedException Unsupported(string construct, string message, AqlPosition position) =>
        new(new AqlIssue(AqlIssueKind.Unsupported, message, position, construct));

    private int Nested(int depth, Lexeme start)
    {
        if (depth >= AqlParser.MaxNestingDepth)
        {
            throw new ParseAbortedException(new AqlIssue(AqlIssueKind.LimitExceeded,
                $"Nesting exceeds the maximum depth of {AqlParser.MaxNestingDepth}.", At(start)));
        }

        // The numeric cap bounds the grammar's own recursion, not the caller's stack: a parse that starts on an
        // already deep stack can run out of room before reaching it. Fixed text, as nothing here is query-derived.
        try
        {
            _ensureStack();
        }
        catch (InsufficientExecutionStackException)
        {
            throw new ParseAbortedException(new AqlIssue(AqlIssueKind.LimitExceeded,
                "Nesting exceeds the available stack.", At(start)));
        }

        return depth + 1;
    }

    private static void CheckCurrent(TokenList<K> input)
    {
        Lexeme token = Current(input);
        if (AqlTokenizer.IsInvalid(token.Kind))
        {
            throw new ParseAbortedException(new AqlIssue(AqlIssueKind.Syntax, AqlTokenizer.InvalidMessage(token),
                new AqlPosition(token.Position.Line, token.Position.Column)));
        }
    }

    // This is the only consuming primitive. Eager tokenization must have the same failure order as
    // reading the next token immediately after consuming the current one.
    private static TokenListParser<K, Lexeme> Checked(TokenListParser<K, Lexeme> parser) => input =>
    {
        TokenListParserResult<K, Lexeme> result = parser(input);
        if (result.HasValue)
        {
            CheckCurrent(result.Remainder);
        }

        return result;
    };

    private static TokenListParser<K, Lexeme> Kind(K kind) => Terminals[(int)kind];

    private static TokenListParser<K, Lexeme> Word(string word) => Keywords[word];

    private TokenListParser<K, Lexeme> Required(TokenListParser<K, Lexeme> parser, string expected) => input =>
    {
        TokenListParserResult<K, Lexeme> result = parser(input);
        return result.HasValue ? result : throw Syntax($"Expected {expected}, found {Describe(Current(input))}.", Current(input));
    };

    private TokenListParser<K, Lexeme> Expect(K kind, string expected) => Required(Kind(kind), expected);

    private static TokenListParser<K, T> Constant<T>(T value) => Superpower.Parse.Return<K, T>(value);

    // Select a single production at parse time. This also defers construction across recursive edges.
    private static TokenListParser<K, T> Decide<T>(Func<TokenList<K>, TokenListParser<K, T>> choose) =>
        input => choose(input)(input);

    private static TokenListParser<K, T> Logical<T>(
        TokenListParser<K, T> term,
        Func<ImmutableArray<T>, T> and,
        Func<ImmutableArray<T>, T> or) =>
        term.AtLeastOnceDelimitedBy(Word("AND")).Select(items => items.Length == 1 ? items[0] : and([.. items]))
            .AtLeastOnceDelimitedBy(Word("OR")).Select(items => items.Length == 1 ? items[0] : or([.. items]));
}
