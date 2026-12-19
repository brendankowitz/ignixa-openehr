// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// How many warnings of one code the simplified-format reads of a command, or one web template generation, reported. The
/// code is one of <see cref="Codes"/> (reads) or <see cref="WebTemplateCodes"/> (a web template), or <see cref="Other"/>
/// for a warning code this server does not know; a warning is counted by its code alone, never its message or path.
/// </summary>
/// <param name="Code">The warning code.</param>
/// <param name="Count">How many warnings had it; at least 1.</param>
public sealed record SdtWarningCount(string Code, int Count)
{
    /// <summary>The code a warning of an unknown code is counted under.</summary>
    public const string Other = "other";

    /// <summary>The warning codes of the simplified-format reads, in the order the counts are listed.</summary>
    public static ImmutableArray<string> Codes { get; } =
        ["context-overridden", "context-unused", "assumed-reference", "assumed-terminology", "defaulted-time"];

    /// <summary>
    /// The warning codes of web template generation, in the order the counts are listed. The last,
    /// <c>diagnostic-limit</c>, is the generator's single final warning when it stopped recording warnings, so the other
    /// counts are of the warnings it recorded, not of every one it met. Template parser warnings other than
    /// <c>unaddressable-children</c> and <c>unapplied-template-constraint</c> are counted as <see cref="Other"/>.
    /// </summary>
    public static ImmutableArray<string> WebTemplateCodes { get; } =
    [
        "unaddressable-children",
        "unapplied-template-constraint",
        "no-template-language",
        "missing-term",
        "duplicate-term-binding",
        "unrecognised-code-reference",
        "unrepresented-constraint",
        "diagnostic-limit",
    ];

    /// <summary>
    /// Counts the <see cref="SdtIssueSeverity.Warning"/> issues of <paramref name="issues"/> by code, in the order of
    /// <see cref="Codes"/> and then <see cref="Other"/>, omitting codes with none. At most six counts, each at most the
    /// number of issues: one read's are bounded by its <c>MaxIssues</c>, so the warnings of several reads counted together
    /// (a contribution's payloads) by the sum of theirs.
    /// </summary>
    internal static ImmutableArray<SdtWarningCount> Of(IEnumerable<SdtIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        return CountByCode(issues.Where(issue => issue.Severity == SdtIssueSeverity.Warning).Select(issue => issue.Code), Codes);
    }

    /// <summary>
    /// Counts the warnings of a web template (<see cref="WebTemplate.Issues"/>, all warnings) by code, in the order of
    /// <see cref="WebTemplateCodes"/> and then <see cref="Other"/>, omitting codes with none. At most nine counts, which
    /// together are at most the generator's bounded number of warnings.
    /// </summary>
    internal static ImmutableArray<SdtWarningCount> OfWebTemplate(IEnumerable<WebTemplateIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        return CountByCode(issues.Select(issue => issue.Code), WebTemplateCodes);
    }

    private static ImmutableArray<SdtWarningCount> CountByCode(IEnumerable<string> warningCodes, ImmutableArray<string> known)
    {
        int[] counts = new int[known.Length + 1];
        foreach (string code in warningCodes)
        {
            int index = known.IndexOf(code, StringComparer.Ordinal);
            counts[index < 0 ? known.Length : index]++;
        }

        ImmutableArray<SdtWarningCount>.Builder warnings = ImmutableArray.CreateBuilder<SdtWarningCount>();
        for (int i = 0; i < counts.Length; i++)
        {
            if (counts[i] > 0)
            {
                warnings.Add(new SdtWarningCount(i < known.Length ? known[i] : Other, counts[i]));
            }
        }

        return warnings.ToImmutable();
    }
}
