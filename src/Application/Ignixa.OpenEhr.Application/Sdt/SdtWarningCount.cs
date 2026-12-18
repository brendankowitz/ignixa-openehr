// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// How many warnings of one code the simplified-format reads of a command reported. The code is one of
/// <see cref="Codes"/>, or <see cref="Other"/> for a warning code this server does not know; a warning is counted by its
/// code alone, never its message or path.
/// </summary>
/// <param name="Code">The warning code.</param>
/// <param name="Count">How many warnings had it; at least 1.</param>
public sealed record SdtWarningCount(string Code, int Count)
{
    /// <summary>The code a warning of an unknown code is counted under.</summary>
    public const string Other = "other";

    /// <summary>The warning codes of the simplified formats, in the order the counts are listed.</summary>
    public static ImmutableArray<string> Codes { get; } =
        ["context-overridden", "context-unused", "assumed-reference", "assumed-terminology", "defaulted-time"];

    /// <summary>
    /// Counts the <see cref="SdtIssueSeverity.Warning"/> issues of <paramref name="issues"/> by code, in the order of
    /// <see cref="Codes"/> and then <see cref="Other"/>, omitting codes with none. At most six counts, each at most the
    /// number of issues (which a read bounds by its <c>MaxIssues</c>).
    /// </summary>
    internal static ImmutableArray<SdtWarningCount> Of(IEnumerable<SdtIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        int[] counts = new int[Codes.Length + 1];
        foreach (SdtIssue issue in issues.Where(issue => issue.Severity == SdtIssueSeverity.Warning))
        {
            int index = Codes.IndexOf(issue.Code, StringComparer.Ordinal);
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
