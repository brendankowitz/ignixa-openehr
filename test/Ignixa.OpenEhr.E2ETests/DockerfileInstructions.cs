// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Reads a Dockerfile as the instructions the builder executes, each on one line: comment lines (first non-blank
/// character <c>#</c>, which includes parser directives) and blank lines are dropped, also inside a continuation, as the
/// builder drops them; a line ending in <c>\</c> (trailing blanks allowed) is joined to the next with nothing in
/// between, as the builder joins it; white space runs become one space and the keyword is upper-cased (keywords are
/// case-insensitive). A minimal reader for guard tests, not a full parser. It fails closed on what it does not read: it
/// throws <see cref="NotSupportedException"/> for a heredoc (any <c>&lt;&lt;</c> in a joined instruction, also one split
/// across a continuation, which is broader than the builder's heredoc rule) and for an <c>escape</c> parser directive
/// (on any comment line, although the builder honours one only at the top).
/// </summary>
internal static partial class DockerfileInstructions
{
    public const string HeredocNotSupported =
        "The Dockerfile uses a heredoc (<<), which this reader does not parse; the guard fails rather than read the heredoc's lines as instructions.";

    public const string EscapeDirectiveNotSupported =
        "The Dockerfile sets an escape parser directive, which this reader does not support; the guard fails rather than join lines with the wrong escape character.";

    [GeneratedRegex(@"\\[ \t]*$")]
    private static partial Regex Continuation();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    [GeneratedRegex(@"^\s*#\s*escape\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex EscapeDirective();

    public static IReadOnlyList<string> Parse(string dockerfile)
    {
        var instructions = new List<string>();
        var current = new StringBuilder();
        foreach (string line in dockerfile.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            string trimmed = line.Trim();
            if (EscapeDirective().IsMatch(line))
            {
                throw new NotSupportedException(EscapeDirectiveNotSupported);
            }

            if (trimmed.Length == 0 || trimmed.StartsWith('#', StringComparison.Ordinal))
            {
                continue;
            }

            // The builder removes the `\` and the line break and inserts nothing, so `<\` then `<EOF` is `<<EOF`.
            Match continuation = Continuation().Match(line);
            current.Append(continuation.Success ? line[..continuation.Index] : line);
            if (!continuation.Success)
            {
                instructions.Add(Complete(current.ToString()));
                current.Clear();
            }
        }

        if (current.ToString().Trim().Length > 0)
        {
            instructions.Add(Complete(current.ToString()));
        }

        return instructions;
    }

    // Checked on the joined instruction, not on its physical lines: an operator split across a continuation is only
    // whole here. Each physical line is part of one joined instruction, so this also covers a `<<` on any one line.
    private static string Complete(string instruction)
    {
        if (instruction.Contains("<<", StringComparison.Ordinal))
        {
            throw new NotSupportedException(HeredocNotSupported);
        }

        string text = WhiteSpace().Replace(instruction, " ").Trim();
        int space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? text.ToUpperInvariant() : text[..space].ToUpperInvariant() + text[space..];
    }
}
