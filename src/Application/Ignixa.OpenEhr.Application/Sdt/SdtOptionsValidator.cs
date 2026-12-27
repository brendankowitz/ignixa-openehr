// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using System.Text;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// Validates <see cref="SdtOptions"/> (M1-F29; <see cref="SdtOptions.MaxElapsedTime"/>, M1-23). Every failure is reported, in option order, except that a list over the row
/// count or the UTF-8 byte budget is refused on that rule alone, before any row is checked. A message names the option by
/// its index and field (<c>TerminologyRows[i].Code</c>) and the rule, and never quotes a configured value: a display
/// text is the operator's own terminology.
/// </summary>
public static class SdtOptionsValidator
{
    private static readonly string[] AllowedGroupNames =
    [
        "participation mode",
        "setting",
        "composition category",
        "instruction states",
    ];

    /// <summary>The most rows the options may hold.</summary>
    public const int MaxRows = 4096;

    /// <summary>The most UTF-8 bytes the four fields of all rows may total.</summary>
    public const int MaxTotalUtf8Bytes = 1024 * 1024;

    /// <summary>The most UTF-16 code units of a language.</summary>
    public const int MaxLanguageLength = 16;

    /// <summary>The most UTF-16 code units of a code.</summary>
    public const int MaxCodeLength = 64;

    /// <summary>The most UTF-16 code units of a display text.</summary>
    public const int MaxDisplayLength = 512;

    /// <summary>The terminology groups a row may name, matched ordinally.</summary>
    public static IReadOnlySet<string> Groups { get; } = AllowedGroupNames.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Returns every failure of <paramref name="options"/>; empty when they are valid.</summary>
    public static IReadOnlyList<string> Validate(SdtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> failures = [];
        if (options.MaxElapsedTime <= TimeSpan.Zero || options.MaxElapsedTime == TimeSpan.MaxValue)
        {
            failures.Add("MaxElapsedTime: the elapsed-time limit is not greater than zero and less than TimeSpan.MaxValue.");
        }

        IList<SdtTerminologyRowOptions> rows = options.TerminologyRows;
        if (rows.Count > MaxRows)
        {
            // Nothing else is checked: the failures of an oversized list would only repeat per row.
            failures.Add($"TerminologyRows: more than {MaxRows} rows are configured.");
            return failures;
        }

        if (ExceedsByteBudget(rows))
        {
            // Likewise nothing else is checked, and the count stopped at the first row over the budget.
            failures.Add($"TerminologyRows: the rows total more than {MaxTotalUtf8Bytes} bytes of UTF-8.");
            return failures;
        }

        List<(int Index, SdtTerminologyRow Row)> valid = [];
        for (int i = 0; i < rows.Count; i++)
        {
            SdtTerminologyRowOptions? row = rows[i];
            if (row is null)
            {
                failures.Add($"TerminologyRows[{i}]: the row is not set.");
                continue;
            }

            int before = failures.Count;
            ValidateGroup(row.Group, i, failures);
            ValidateText(row.Language, "Language", "language", MaxLanguageLength, i, failures);
            ValidateText(row.Code, "Code", "code", MaxCodeLength, i, failures);
            ValidateText(row.Display, "Display", "display", MaxDisplayLength, i, failures);
            if (failures.Count == before)
            {
                valid.Add((i, new SdtTerminologyRow(row.Group!, row.Language!, row.Code!, row.Display!)));
            }
        }

        ValidateConsistency(valid, failures);
        return failures;
    }

    private static bool ExceedsByteBudget(IList<SdtTerminologyRowOptions> rows)
    {
        // Counted against what is left of the budget, so no field is scanned past it and the total never overflows.
        long remaining = MaxTotalUtf8Bytes;
        foreach (SdtTerminologyRowOptions? row in rows)
        {
            if (row is null)
            {
                continue;
            }

            foreach (string? field in (ReadOnlySpan<string?>)[row.Group, row.Language, row.Code, row.Display])
            {
                remaining -= Utf8BytesWithin(field, remaining);
                if (remaining < 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the UTF-8 byte count of <paramref name="text"/> when it can fit in <paramref name="remaining"/> bytes, and
    /// <c>remaining + 1</c> (over the budget, not the true count) when it cannot. Every UTF-16 code unit takes at least one
    /// byte, so a longer text is over the budget without being read; any other is read once, at most
    /// <paramref name="remaining"/> characters.
    /// </summary>
    internal static long Utf8BytesWithin(string? text, long remaining) =>
        text is null ? 0 : text.Length > remaining ? remaining + 1 : Encoding.UTF8.GetByteCount(text);

    private static void ValidateGroup(string? group, int index, List<string> failures)
    {
        if (group is null)
        {
            failures.Add($"TerminologyRows[{index}].Group: the group is not set.");
        }
        else if (!Groups.Contains(group))
        {
            failures.Add(
                $"TerminologyRows[{index}].Group: the group is not one of {string.Join(", ", AllowedGroupNames)}.");
        }
    }

    private static void ValidateText(string? text, string field, string noun, int maxLength, int index, List<string> failures)
    {
        string? rule = text switch
        {
            null => "is blank",
            _ when string.IsNullOrWhiteSpace(text) => "is blank",
            _ when text.Length > maxLength => $"is longer than {maxLength} characters",
            _ when char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) => "has leading or trailing whitespace",
            _ when text.Any(char.IsControl) => "has a control character",
            _ => null,
        };
        if (rule is not null)
        {
            failures.Add($"TerminologyRows[{index}].{field}: the {noun} {rule}.");
        }
    }

    // Only rows that are valid on their own are compared, so one defect is reported once, at its own row.
    private static void ValidateConsistency(List<(int Index, SdtTerminologyRow Row)> valid, List<string> failures)
    {
        Dictionary<SdtTerminologyRow, int> byRow = [];
        Dictionary<(string Group, string Language, string Code), int> byCode = [];
        Dictionary<(string Group, string Language, string Display), int> byDisplay = [];
        Dictionary<string, (string Group, int Index)> groupOfCode = new(StringComparer.Ordinal);
        foreach ((int index, SdtTerminologyRow row) in valid)
        {
            if (byRow.TryGetValue(row, out int repeated))
            {
                failures.Add($"TerminologyRows[{index}]: the row repeats TerminologyRows[{repeated}].");
                continue;
            }

            byRow[row] = index;
            if (!byCode.TryAdd((row.Group, row.Language, row.Code), index))
            {
                failures.Add(
                    $"TerminologyRows[{index}].Display: the group, code and language already have another display in TerminologyRows[{byCode[(row.Group, row.Language, row.Code)]}] (conflicting rubric).");
            }

            if (!byDisplay.TryAdd((row.Group, row.Language, row.Display), index))
            {
                failures.Add(
                    $"TerminologyRows[{index}].Display: the display is already used for another code in the same group and language by TerminologyRows[{byDisplay[(row.Group, row.Language, row.Display)]}] (ambiguous display lookup).");
            }

            if (!groupOfCode.TryAdd(row.Code, (row.Group, index)) && groupOfCode[row.Code].Group != row.Group)
            {
                failures.Add(
                    $"TerminologyRows[{index}].Code: the code is already used in another group by TerminologyRows[{groupOfCode[row.Code].Index}].");
            }
        }
    }
}
