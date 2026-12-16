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
/// builder drops them; a line ending in <c>\</c> (trailing blanks allowed) continues on the next; white space runs become
/// one space and the keyword is upper-cased (keywords are case-insensitive). A minimal reader for guard tests, not a
/// full parser: it assumes the default escape character and does not read heredocs.
/// </summary>
internal static partial class DockerfileInstructions
{
    [GeneratedRegex(@"\\[ \t]*$")]
    private static partial Regex Continuation();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    public static IReadOnlyList<string> Parse(string dockerfile)
    {
        var instructions = new List<string>();
        var current = new StringBuilder();
        foreach (string line in dockerfile.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            Match continuation = Continuation().Match(line);
            current.Append(continuation.Success ? line[..continuation.Index] : line).Append(' ');
            if (!continuation.Success)
            {
                instructions.Add(Normalise(current.ToString()));
                current.Clear();
            }
        }

        if (current.ToString().Trim().Length > 0)
        {
            instructions.Add(Normalise(current.ToString()));
        }

        return instructions;
    }

    private static string Normalise(string instruction)
    {
        string text = WhiteSpace().Replace(instruction, " ").Trim();
        int space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? text.ToUpperInvariant() : text[..space].ToUpperInvariant() + text[space..];
    }
}