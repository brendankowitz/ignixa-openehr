// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// How many warnings of one code the simplified-format reads of a command and the web template they used, or one web
/// template generation, or one example generation, reported. The code is one of <see cref="Codes"/>, or <see cref="Other"/>
/// for a warning code this server does not know; a warning is counted by its code alone, never its message or path.
/// </summary>
/// <param name="Code">The warning code.</param>
/// <param name="Count">How many warnings had it; at least 1.</param>
public sealed record SdtWarningCount(string Code, int Count)
{
    /// <summary>The code a warning of an unknown code is counted under.</summary>
    public const string Other = "other";

    /// <summary>
    /// The warning codes every response counts, in the order the counts are listed: the five of the simplified-format
    /// reads, then the eight of web template generation. The last, <c>diagnostic-limit</c>, is the generator's single final
    /// warning when it stopped recording warnings, so the other web template counts are of the warnings it recorded, not of
    /// every one it met. Template parser warnings other than <c>unaddressable-children</c> and
    /// <c>unapplied-template-constraint</c> are counted as <see cref="Other"/>.
    /// </summary>
    public static ImmutableArray<string> Codes { get; } =
    [
        "context-overridden",
        "context-unused",
        "assumed-reference",
        "assumed-terminology",
        "defaulted-time",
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
    /// Counts the <see cref="SdtIssueSeverity.Warning"/> issues of <paramref name="readIssues"/> and the warnings of
    /// <paramref name="webTemplateIssues"/> (<see cref="WebTemplate.Issues"/>, all warnings) together by code, in the order
    /// of <see cref="Codes"/> and then <see cref="Other"/>, omitting codes with none: a code from both is one count, their
    /// sum. At most fourteen counts, which together are at most the number of issues given.
    /// </summary>
    internal static ImmutableArray<SdtWarningCount> Of(IEnumerable<SdtIssue> readIssues, IEnumerable<WebTemplateIssue> webTemplateIssues)
    {
        ArgumentNullException.ThrowIfNull(readIssues);
        ArgumentNullException.ThrowIfNull(webTemplateIssues);
        int[] counts = new int[Codes.Length + 1];
        IEnumerable<string> warningCodes = readIssues.Where(issue => issue.Severity == SdtIssueSeverity.Warning).Select(issue => issue.Code)
            .Concat(webTemplateIssues.Select(issue => issue.Code));
        foreach (string code in warningCodes)
        {
            int index = Codes.IndexOf(code, StringComparer.Ordinal);
            counts[index < 0 ? Codes.Length : index]++;
        }

        ImmutableArray<SdtWarningCount>.Builder warnings = ImmutableArray.CreateBuilder<SdtWarningCount>();
        for (int i = 0; i < counts.Length; i++)
        {
            if (counts[i] > 0)
            {
                warnings.Add(new SdtWarningCount(i < Codes.Length ? Codes[i] : Other, counts[i]));
            }
        }

        return warnings.ToImmutable();
    }
}
