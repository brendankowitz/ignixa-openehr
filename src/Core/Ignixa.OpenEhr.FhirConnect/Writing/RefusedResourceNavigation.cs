// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.FhirPath.Parser;
using Superpower;
using Superpower.Model;
using Superpower.Parsers;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Classifies a refused target from the same significant tokens used to read its writer steps. Only the first
/// potential resource member matters: names inside calls, indexers, comments and literals do not navigate from the root.
/// </summary>
internal static class RefusedResourceNavigation
{
    private static readonly TextParser<TextSpan> LeadingComment = Comment.CStyle.Or(Comment.CPlusPlusStyle);

    [ThreadStatic]
    private static Func<string, Result<TokenList<FhirPathTokenKind>>>? _tokenize;

    public static TokenList<FhirPathTokenKind> Tokenize(string text, out char marker, out int groups)
    {
        // The non-trivia tokenizer ignores comments even where adjacent comment tokens need delimiters.
        var tokenize = _tokenize ??= FhirPathTokenizer.Create().TryTokenize;
        marker = '\0';
        groups = 0;
        var lead = new TextSpan(text);
        while (!lead.IsAtEnd)
        {
            var ch = lead[0];
            if (ch == '(' || char.IsWhiteSpace(ch))
            {
                groups += ch == '(' ? 1 : 0;
                lead = lead.ConsumeChar().Remainder;
                continue;
            }

            if (ch == '/' && LeadingComment(lead) is { HasValue: true } comment)
            {
                lead = comment.Remainder;
                continue;
            }

            // These writer-only markers are illegal in a standalone route. Skip just the marker before spending
            // the tokenizer budget on its significant suffix. A published axis such as $this stays in the stream.
            if (ch == '#' || (ch == '$' && MayStartMappingAnchor(text.AsSpan(lead.Position.Absolute))))
            {
                marker = ch;
                return PublishedFhirPathParser.TokenizePrefix(text[(lead.Position.Absolute + 1)..], tokenize);
            }

            break;
        }

        groups = 0;
        return PublishedFhirPathParser.TokenizePrefix(text, tokenize);

        // A trivia prefix only makes the dollar a candidate. The first significant token must still be the exact name.
        static bool MayStartMappingAnchor(ReadOnlySpan<char> text) =>
            text.StartsWith("$resource", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("$fhirRoot", StringComparison.OrdinalIgnoreCase)
            || (text.Length > 1 && char.IsWhiteSpace(text[1]))
            || text.StartsWith("$/*", StringComparison.Ordinal)
            || text.StartsWith("$//", StringComparison.Ordinal);
    }

    public static bool MayNameMeta(TokenList<FhirPathTokenKind> tokens, char marker, int groups, bool atResourceRoot)
    {
        var needsDot = marker == '$';
        if (needsDot)
        {
            if (tokens.IsAtEnd)
            {
                return false;
            }

            var anchor = Take(ref tokens);
            var name = anchor.Span.Source.AsSpan(anchor.Position.Absolute, anchor.Span.Length);
            if (anchor.Kind != FhirPathTokenKind.Identifier
                || !(name.Equals("resource", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("fhirRoot", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            atResourceRoot = true;
        }

        while (!tokens.IsAtEnd)
        {
            var token = Take(ref tokens);
            if (token.Kind == FhirPathTokenKind.LeftParen && !needsDot)
            {
                groups++;
                continue;
            }

            if (token.Kind == FhirPathTokenKind.RightParen && groups > 0)
            {
                groups--;
                continue;
            }

            if (needsDot)
            {
                if (token.Kind != FhirPathTokenKind.Dot)
                {
                    return false;
                }

                needsDot = false;
                continue;
            }

            var spelling = token.Span.Source.AsSpan(token.Position.Absolute, token.Span.Length);
            if (token.Kind == FhirPathTokenKind.ExternalConstant && spelling is "%resource" or "%rootResource")
            {
                atResourceRoot = true;
                needsDot = true;
                continue;
            }

            if (!atResourceRoot)
            {
                return false;
            }

            switch (token.Kind)
            {
                case FhirPathTokenKind.Identifier or FhirPathTokenKind.DelimitedIdentifier
                    or FhirPathTokenKind.As or FhirPathTokenKind.Is or FhirPathTokenKind.In or FhirPathTokenKind.Contains:
                    var next = tokens.ConsumeToken();
                    if (marker == '#')
                    {
                        marker = '\0';
                    }
                    else if (next.HasValue && next.Value.Kind == FhirPathTokenKind.LeftParen)
                    {
                        tokens = next.Remainder;
                        if (!SkipNested(ref tokens, FhirPathTokenKind.RightParen))
                        {
                            return false;
                        }
                    }
                    else
                    {
                        // Published 0.6.108 strips either delimiter pair without interpreting escapes in names.
                        return (token.Kind == FhirPathTokenKind.DelimitedIdentifier ? spelling[1..^1] : spelling) is "meta";
                    }

                    needsDot = true;
                    break;
                case FhirPathTokenKind.LeftBracket:
                    if (!SkipNested(ref tokens, FhirPathTokenKind.RightBracket))
                    {
                        return false;
                    }

                    needsDot = true;
                    break;
                case FhirPathTokenKind.Dot:
                    break;
                case FhirPathTokenKind.Axis when spelling is "$this":
                    needsDot = true;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    private static Token<FhirPathTokenKind> Take(ref TokenList<FhirPathTokenKind> tokens)
    {
        var result = tokens.ConsumeToken();
        tokens = result.Remainder;
        return result.Value;
    }

    private static bool SkipNested(ref TokenList<FhirPathTokenKind> tokens, FhirPathTokenKind closingKind)
    {
        Stack<FhirPathTokenKind> closing = new();
        closing.Push(closingKind);
        while (!tokens.IsAtEnd)
        {
            var kind = Take(ref tokens).Kind;
            switch (kind)
            {
                case FhirPathTokenKind.LeftParen or FhirPathTokenKind.LeftBracket or FhirPathTokenKind.LeftBrace:
                    closing.Push(Closing(kind));
                    break;
                case FhirPathTokenKind.RightParen or FhirPathTokenKind.RightBracket or FhirPathTokenKind.RightBrace:
                    if (closing.Pop() != kind)
                    {
                        return false;
                    }

                    if (closing.Count == 0)
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;

        static FhirPathTokenKind Closing(FhirPathTokenKind kind) => kind switch
        {
            FhirPathTokenKind.LeftParen => FhirPathTokenKind.RightParen,
            FhirPathTokenKind.LeftBracket => FhirPathTokenKind.RightBracket,
            _ => FhirPathTokenKind.RightBrace,
        };
    }
}
