// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Superpower;
using Superpower.Model;
using K = Ignixa.OpenEhr.Paths.ArchetypePathTokenKind;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// Forward-only, two-mode tokenizer for archetype paths. It never fails: malformed text becomes one of the invalid
/// <see cref="ArchetypePathTokenKind"/>s and tokenizing stops there, since the grammar cannot read past it.
/// <para>
/// Path mode (the start, and after <c>]</c>) skips nothing, so whitespace there is unexpected. Predicate mode (after
/// <c>[</c>) skips <see cref="char.IsWhiteSpace(char)"/> between tokens, and <c>/</c> is a word character, so
/// <c>name/value</c> is one word. Quoted strings are read whole wherever they start; the grammar reports a malformed
/// one only where it expects a quoted string.
/// </para>
/// It keeps no state between calls, so one instance can tokenize concurrently.
/// </summary>
internal sealed class ArchetypePathTokenizer : Tokenizer<K>
{
    /// <summary>True for the kinds that are malformed text rather than a token.</summary>
    public static bool IsInvalid(K kind) => kind >= K.Unexpected;

    /// <summary>Predicate words: ASCII letters and digits, and <c>_ . : - % / $</c>.</summary>
    public static bool IsWordChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or ':' or '-' or '%' or '/' or '$';

    public static bool IsOperatorChar(char c) => c is '=' or '!' or '<' or '>';

    protected override IEnumerable<Result<K>> Tokenize(TextSpan span)
    {
        var text = span.Source!;
        var cursor = span;
        var offset = span.Position.Absolute;
        var inPredicate = false;
        while (true)
        {
            if (inPredicate)
            {
                while (offset < text.Length && char.IsWhiteSpace(text[offset]))
                {
                    offset++;
                }
            }

            if (offset >= text.Length)
            {
                yield break;
            }

            var (kind, end) = inPredicate ? ReadPredicateToken(text, offset) : ReadPathToken(text, offset);

            // Skipping forward from the previous token keeps Superpower's line and column bookkeeping linear.
            var location = cursor.Skip(offset - cursor.Position.Absolute);
            cursor = location.Skip(end - offset);
            yield return Result.Value(kind, location, cursor);
            if (IsInvalid(kind))
            {
                yield break;
            }

            offset = end;
            inPredicate = kind switch
            {
                K.LeftBracket => true,
                K.RightBracket => false,
                _ => inPredicate,
            };
        }
    }

    private static (K Kind, int End) ReadPathToken(string text, int offset)
    {
        var c = text[offset];
        if (c == '/')
        {
            return (K.Slash, offset + 1);
        }

        if (c == '[')
        {
            return (K.LeftBracket, offset + 1);
        }

        if (char.IsAsciiLetter(c) || c == '_')
        {
            var end = offset + 1;
            while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_'))
            {
                end++;
            }

            return (K.Name, end);
        }

        // "..." or "..x" is not a parent step; its first '.' is unexpected.
        var isParent = c == '.' && offset + 1 < text.Length && text[offset + 1] == '.'
            && (offset + 2 == text.Length || text[offset + 2] is '/' or '[');
        return isParent ? (K.Parent, offset + 2) : (K.Unexpected, offset + 1);
    }

    private static (K Kind, int End) ReadPredicateToken(string text, int offset)
    {
        var c = text[offset];
        return c switch
        {
            ']' => (K.RightBracket, offset + 1),
            ',' => (K.Comma, offset + 1),
            '\'' or '"' => ReadQuoted(text, offset),
            _ when IsOperatorChar(c) => (K.Operator, RunEnd(text, offset, IsOperatorChar)),
            _ when IsWordChar(c) => (K.Word, RunEnd(text, offset, IsWordChar)),
            _ => (K.Unexpected, offset + 1),
        };
    }

    // A bad escape ends after the escaped code unit, so the escape is the token's last two units. A backslash that
    // ends the text leaves the string unterminated.
    private static (K Kind, int End) ReadQuoted(string text, int start)
    {
        var quote = text[start];
        var offset = start + 1;
        while (offset < text.Length)
        {
            var c = text[offset];
            if (c == quote)
            {
                return (K.Quoted, offset + 1);
            }

            if (c == '\\')
            {
                if (offset + 1 == text.Length)
                {
                    break;
                }

                if (text[offset + 1] is not ('\'' or '"' or '\\'))
                {
                    return (K.BadEscape, offset + 2);
                }

                offset += 2;
                continue;
            }

            offset++;
        }

        return (K.Unterminated, text.Length);
    }

    private static int RunEnd(string text, int offset, Func<char, bool> member)
    {
        var end = offset;
        while (end < text.Length && member(text[end]))
        {
            end++;
        }

        return end;
    }
}
