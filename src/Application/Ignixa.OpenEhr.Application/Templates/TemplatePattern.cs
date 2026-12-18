// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// The ITS-REST template listing patterns: <c>*</c> matches any run of characters, none included; every other character
/// matches itself, ordinally (no case folding, no trimming); a pattern matches only a whole value.
/// </summary>
internal static class TemplatePattern
{
    private const char Wildcard = '*';

    /// <summary>Whether <paramref name="pattern"/> matches the whole of <paramref name="value"/>.</summary>
    /// <remarks>
    /// Greedy matching that backtracks only to the last wildcard seen: a later wildcard can absorb whatever an earlier one
    /// would have, so no other backtracking is needed, and the work is bounded by the pattern's length times the value's.
    /// </remarks>
    public static bool Matches(string pattern, string value)
    {
        int p = 0;
        int v = 0;
        int lastWildcard = -1;
        int resumeAt = 0;
        while (v < value.Length)
        {
            if (p < pattern.Length && pattern[p] == Wildcard)
            {
                lastWildcard = p++;
                resumeAt = v;
            }
            else if (p < pattern.Length && pattern[p] == value[v])
            {
                p++;
                v++;
            }
            else if (lastWildcard >= 0)
            {
                // The last wildcard absorbs one more character, and matching resumes after it.
                p = lastWildcard + 1;
                v = ++resumeAt;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == Wildcard)
        {
            p++;
        }

        return p == pattern.Length;
    }
}
