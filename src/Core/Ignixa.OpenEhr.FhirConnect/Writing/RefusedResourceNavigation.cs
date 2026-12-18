// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.FhirPath.Parser;
using Superpower.Model;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Classifies a refused target that has no writer element prefix. Only the first potential resource member matters:
/// names inside calls, indexers, comments and literals do not navigate from the resource root.
/// </summary>
internal static class RefusedResourceNavigation
{
    [ThreadStatic]
    private static Func<string, Result<TokenList<FhirPathTokenKind>>>? _tokenize;

    public static bool MayNameMeta(string text, bool atResourceRoot)
    {
        // The non-trivia tokenizer ignores comments even where adjacent comment tokens need delimiters.
        var tokenize = _tokenize ??= FhirPathTokenizer.Create().TryTokenize;
        var tokens = PublishedFhirPathParser.TokenizePrefix(text, tokenize, out var refusedAt);
        var marker = '\0';
        var groups = 0;
        if (refusedAt is { } offset && text[offset] is '$' or '#' && tokens.All(token => token.Kind == FhirPathTokenKind.LeftParen))
        {
            // These markers are not published tokens. Recover one suffix for a mapping anchor or the pinned
            // opaque #name prefix, never by searching arbitrary text after a bad token or inside a comment.
            marker = text[offset];
            groups = tokens.Count();
            tokens = PublishedFhirPathParser.TokenizePrefix(text[(offset + 1)..], tokenize, out _);
        }

        var needsDot = false;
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
            if (marker == '$')
            {
                if (token.Kind != FhirPathTokenKind.Identifier
                    || !(spelling.Equals("resource", StringComparison.OrdinalIgnoreCase)
                        || spelling.Equals("fhirRoot", StringComparison.OrdinalIgnoreCase)))
                {
                    return false;
                }

                atResourceRoot = true;
                needsDot = true;
                marker = '\0';
                continue;
            }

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
