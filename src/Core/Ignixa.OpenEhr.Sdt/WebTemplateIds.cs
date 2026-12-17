// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Node id generation (openEHR Simplified Formats 4.2.1).</summary>
internal static class WebTemplateIds
{
    private const string FallbackId = "id";

    /// <summary>
    /// Builds the id for a node name: characters other than letters, ASCII digits, <c>_</c>, <c>.</c> and <c>-</c>
    /// become <c>_</c>, runs of <c>_</c> collapse, the result is lowercased and trimmed of <c>_</c>, an empty
    /// result becomes <c>id</c> and a leading digit gets an <c>a</c> prefix.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "The Simplified Formats specification defines ids as lowercase.")]
    public static string FromName(string name)
    {
        var builder = new StringBuilder(name.Length + 1);
        foreach (var rune in name.EnumerateRunes())
        {
            var isSeparator = rune.Value == '_' || !IsKept(rune);
            if (!isSeparator)
            {
                builder.Append(rune);
            }
            else if (builder is not [.., '_'])
            {
                builder.Append('_');
            }
        }

        var id = builder.ToString().ToLowerInvariant().Trim('_');
        return id switch
        {
            "" => FallbackId,
            [>= '0' and <= '9', ..] => "a" + id,
            _ => id,
        };
    }

    /// <summary>
    /// Returns the ids of a sibling list made unique: the first occurrence of an id keeps it and later ones get
    /// <c>_1</c>, <c>_2</c>, ... skipping any id that a sibling already carries.
    /// </summary>
    public static string[] MakeUnique(IReadOnlyList<string> ids)
    {
        var taken = new HashSet<string>(ids, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var nextSuffix = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new string[ids.Count];
        for (var index = 0; index < ids.Count; index++)
        {
            var id = ids[index];
            if (seen.Add(id))
            {
                result[index] = id;
                continue;
            }

            var suffix = nextSuffix.GetValueOrDefault(id, 1);
            string candidate;
            do
            {
                candidate = id + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }
            while (!taken.Add(candidate));

            nextSuffix[id] = suffix;
            result[index] = candidate;
        }

        return result;
    }

    // Approximates Java's \p{IsAlphabetic}: letters, letter numbers and combining marks. '_' is handled by the caller.
    private static bool IsKept(Rune rune) =>
        rune.Value is '.' or '-' or (>= '0' and <= '9')
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
}
