// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Reads the compose file as text and checks that each <c>sqlcmd</c> user gets the SA password through the
/// <c>SQLCMDPASSWORD</c> environment variable. Comments never count: a mention in a comment proves nothing about the
/// command. Each check is scoped to its own service block; it is a minimal line reader (top-level <c>services:</c>
/// entries at two-space indentation), not a YAML parser.
/// </summary>
internal static partial class ComposeCredentialHandoff
{
    // SQLCMDPASSWORD="$$MSSQL_SA_PASSWORD" <sqlcmd path> on one command: the assignment is the next word before sqlcmd.
    [GeneratedRegex(@"SQLCMDPASSWORD=(\\""|"")?\$\$MSSQL_SA_PASSWORD(\\""|"")?\s+\S*sqlcmd\b")]
    private static partial Regex InlineHandoff();

    [GeneratedRegex(@"^\s*export\s+SQLCMDPASSWORD=(""?)\$\$MSSQL_SA_PASSWORD\1\s*$")]
    private static partial Regex ExportHandoff();

    // The wrapper definition mentions sqlcmd; a call of the wrapper starts the line with its name.
    [GeneratedRegex(@"\bsqlcmd\b|^\s*sql\s")]
    private static partial Regex SqlcmdUse();

    /// <summary>Null when the sqlserver healthcheck command sets SQLCMDPASSWORD from the container's password for its sqlcmd; otherwise why not.</summary>
    public static string? CheckHealthcheck(string composeText)
    {
        IReadOnlyList<string> lines = ServiceLines(composeText, "sqlserver");
        if (lines.Count == 0)
        {
            return "the sqlserver service was not found";
        }

        string? test = lines.FirstOrDefault(line => line.TrimStart().StartsWith("test:", StringComparison.Ordinal));
        if (test is null)
        {
            return "the sqlserver service has no healthcheck test";
        }

        return InlineHandoff().IsMatch(test)
            ? null
            : "the sqlserver healthcheck test does not set SQLCMDPASSWORD from $$MSSQL_SA_PASSWORD on the same command as sqlcmd";
    }

    /// <summary>Null when the <paramref name="service"/> script exports SQLCMDPASSWORD from the container's password before its first sqlcmd use; otherwise why not.</summary>
    public static string? CheckDbInit(string composeText, string service = "db-init")
    {
        IReadOnlyList<string> lines = ServiceLines(composeText, service);
        if (lines.Count == 0)
        {
            return $"the {service} service was not found";
        }

        int export = IndexOf(lines, line => ExportHandoff().IsMatch(line));
        if (export < 0)
        {
            return $"the {service} script does not export SQLCMDPASSWORD from $$MSSQL_SA_PASSWORD";
        }

        int firstUse = IndexOf(lines, line => SqlcmdUse().IsMatch(line));
        return firstUse >= 0 && export > firstUse
            ? $"the {service} script exports SQLCMDPASSWORD only after it first uses sqlcmd"
            : null;
    }

    /// <summary>The comment-free, non-blank lines of one top-level service of <paramref name="composeText"/>; empty when it is not there.</summary>
    internal static IReadOnlyList<string> ServiceLines(string composeText, string service)
    {
        string[] all = composeText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int services = IndexOf(all, line => line.TrimEnd() == "services:");
        if (services < 0)
        {
            return [];
        }

        int start = IndexOf(all, services + 1, line => line.TrimEnd() == $"  {service}:");
        if (start < 0)
        {
            return [];
        }

        var block = new List<string>();
        for (int i = start + 1; i < all.Length; i++)
        {
            string line = StripComment(all[i]);
            if (line.Trim().Length == 0)
            {
                continue;
            }

            if (line.Length - line.TrimStart().Length <= 2)
            {
                break;
            }

            block.Add(line);
        }

        return block;
    }

    /// <summary>Removes a comment: a <c>#</c> at the start of the line or after whitespace, outside quotes. Backslash escapes the next character.</summary>
    internal static string StripComment(string line)
    {
        char quote = '\0';
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\')
            {
                i++;
            }
            else if (quote == '\0' && (c == '"' || c == '\''))
            {
                quote = c;
            }
            else if (c == quote)
            {
                quote = '\0';
            }
            else if (quote == '\0' && c == '#' && (i == 0 || char.IsWhiteSpace(line[i - 1])))
            {
                return line[..i].TrimEnd();
            }
        }

        return line;
    }

    private static int IndexOf(IReadOnlyList<string> lines, Func<string, bool> match) => IndexOf(lines, 0, match);

    private static int IndexOf(IReadOnlyList<string> lines, int from, Func<string, bool> match)
    {
        for (int i = from; i < lines.Count; i++)
        {
            if (match(lines[i]))
            {
                return i;
            }
        }

        return -1;
    }
}
