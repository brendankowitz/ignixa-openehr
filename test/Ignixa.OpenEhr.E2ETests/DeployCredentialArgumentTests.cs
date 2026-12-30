// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The SQL Server password must not travel as a command-line argument of any process in the compose stack: on a Linux
/// Docker host, container process arguments show up in the host's process list. These read the committed files under
/// <c>deploy/</c>, need no stack, and so are not E2E tests and run in CI. Credentials go to <c>sqlcmd</c> through the
/// <c>SQLCMDPASSWORD</c> environment variable instead.
/// </summary>
public sealed partial class DeployCredentialArgumentTests
{
    private static readonly string[] ScriptExtensions = [".yaml", ".yml", ".sh", ".ps1", ".cmd", ".bat"];

    // sqlcmd's -P takes the password as the next argument; --password and -Password are the spellings of other clients.
    [GeneratedRegex(@"(?<![\w-])(-P|--password|-Password)(?![\w-])")]
    private static partial Regex PasswordOption();

    // A connection-string style Password= (not SQLCMDPASSWORD= or MSSQL_SA_PASSWORD=, which are variable names).
    [GeneratedRegex(@"(?<![\w])Password\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex ConnectionStringPassword();

    [Fact]
    public void GivenDeployFiles_WhenScanned_ThenNoCommandPassesAPasswordArgument()
    {
        var offences = new List<string>();
        foreach ((string file, int number, string line) in ExecutableLines())
        {
            if (PassesPasswordArgument(line))
            {
                offences.Add($"{file}:{number}: {line.Trim()}");
            }
        }

        offences.ShouldBeEmpty("a password argument would be visible in the host's process list; pass it through SQLCMDPASSWORD");
    }

    [Theory]
    [InlineData("sqlcmd -C -S localhost -U sa -P secret -Q \"SELECT 1\"", true)]
    [InlineData("sql() { /opt/mssql-tools18/bin/sqlcmd -U sa -P \"$$MSSQL_SA_PASSWORD\" \"$$@\"; }", true)]
    [InlineData("sqlcmd -S host -U sa --password secret", true)]
    [InlineData("sqlcmd -S host -U sa -Password secret", true)]
    [InlineData("/opt/mssql-tools18/bin/sqlcmd -S \"Server=x;Password=secret\"", true)]
    [InlineData("SQLCMDPASSWORD=\"$$MSSQL_SA_PASSWORD\" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b", false)]
    [InlineData("export SQLCMDPASSWORD=\"$$MSSQL_SA_PASSWORD\"", false)]
    [InlineData("MSSQL_SA_PASSWORD: ${MSSQL_SA_PASSWORD:?set it}", false)]
    [InlineData("docker compose -p oehr-gannet up", false)]
    [InlineData("OpenEhr__Storage__SqlServer__ConnectionString: \"Server=sqlserver,1433;User Id=sa;Password=${MSSQL_SA_PASSWORD}\"", false)]
    public void GivenLine_WhenCheckedForAPasswordArgument_ThenOnlyArgumentsAreFlagged(string line, bool expected)
    {
        PassesPasswordArgument(line).ShouldBe(expected);
    }

    // A password in a connection string on an sqlcmd line is as visible as -P. The server's own connection string is an
    // environment variable, not a process argument, so it is not flagged.
    private static bool PassesPasswordArgument(string line)
        => PasswordOption().IsMatch(line)
            || (line.Contains("sqlcmd", StringComparison.OrdinalIgnoreCase) && ConnectionStringPassword().IsMatch(line));

    private const string HealthcheckHandoff = "SQLCMDPASSWORD=\\\"$$MSSQL_SA_PASSWORD\\\" ";
    private const string DbInitExport = "export SQLCMDPASSWORD=\"$$MSSQL_SA_PASSWORD\"";

    [Fact]
    public void GivenCompose_WhenReadSqlserverHealthcheck_ThenItSetsSqlcmdPasswordFromTheContainerPasswordForItsSqlcmd()
    {
        ComposeCredentialHandoff.CheckHealthcheck(RealCompose()).ShouldBeNull();
    }

    [Fact]
    public void GivenCompose_WhenReadDbInitScript_ThenItExportsSqlcmdPasswordFromTheContainerPasswordBeforeUsingSqlcmd()
    {
        ComposeCredentialHandoff.CheckDbInit(RealCompose()).ShouldBeNull();
    }

    // The mutations below are in-memory variants of the real file: each removes or moves one real handoff and must turn
    // the matching check red, and only that one (each check reads only its own service block).
    [Fact]
    public void GivenHealthcheckHandoffRemoved_WhenChecked_ThenOnlyTheHealthcheckCheckFails()
    {
        string compose = Mutate(RealCompose(), HealthcheckHandoff, string.Empty);

        ComposeCredentialHandoff.CheckHealthcheck(compose).ShouldNotBeNull();
        ComposeCredentialHandoff.CheckDbInit(compose).ShouldBeNull();
    }

    [Fact]
    public void GivenDbInitExportRemoved_WhenChecked_ThenOnlyTheDbInitCheckFails()
    {
        string compose = Mutate(RealCompose(), DbInitExport, string.Empty);

        ComposeCredentialHandoff.CheckDbInit(compose).ShouldNotBeNull();
        ComposeCredentialHandoff.CheckHealthcheck(compose).ShouldBeNull();
    }

    [Fact]
    public void GivenOnlyCommentsMentionTheVariable_WhenChecked_ThenBothChecksFail()
    {
        string compose = Mutate(Mutate(RealCompose(), HealthcheckHandoff, string.Empty), DbInitExport, string.Empty);

        // The earlier whole-file "contains SQLCMDPASSWORD" check would still pass here: the comments say it.
        compose.ShouldContain("SQLCMDPASSWORD");
        ComposeCredentialHandoff.CheckHealthcheck(compose).ShouldNotBeNull();
        ComposeCredentialHandoff.CheckDbInit(compose).ShouldNotBeNull();
    }

    [Fact]
    public void GivenHealthcheckHandoffOnlyInATrailingComment_WhenChecked_ThenTheHealthcheckCheckFails()
    {
        string withoutHandoff = Mutate(RealCompose(), HealthcheckHandoff, string.Empty);
        string compose = Mutate(withoutHandoff, "\\\"SELECT 1\\\" >/dev/null\"]", "\\\"SELECT 1\\\" >/dev/null\"] # SQLCMDPASSWORD=\\\"$$MSSQL_SA_PASSWORD\\\" /opt/mssql-tools18/bin/sqlcmd");

        ComposeCredentialHandoff.CheckHealthcheck(compose).ShouldNotBeNull();
    }

    [Fact]
    public void GivenDbInitExportOnlyInATrailingComment_WhenChecked_ThenTheDbInitCheckFails()
    {
        string compose = Mutate(RealCompose(), DbInitExport, "echo ready # " + DbInitExport);

        ComposeCredentialHandoff.CheckDbInit(compose).ShouldNotBeNull();
    }

    [Fact]
    public void GivenDbInitExportAfterTheSqlcmdWrapper_WhenChecked_ThenTheDbInitCheckFails()
    {
        string withoutExport = Mutate(RealCompose(), DbInitExport, string.Empty);
        string compose = Mutate(withoutExport, "\"$$@\"; }", "\"$$@\"; }\n        " + DbInitExport);

        ComposeCredentialHandoff.CheckDbInit(compose).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("# a comment", "")]
    [InlineData("    # indented comment", "")]
    [InlineData("run it # trailing comment", "run it")]
    [InlineData("echo \"a # b\" # real", "echo \"a # b\"")]
    [InlineData("echo 'a # b'", "echo 'a # b'")]
    [InlineData("n=$${#MSSQL_SA_PASSWORD}", "n=$${#MSSQL_SA_PASSWORD}")]
    [InlineData("case x in *[\\;\\'\\\"]*) # note", "case x in *[\\;\\'\\\"]*)")]
    public void GivenLine_WhenStripComment_ThenOnlyRealCommentsAreRemoved(string line, string expected)
    {
        ComposeCredentialHandoff.StripComment(line).ShouldBe(expected);
    }

    private static string RealCompose() => File.ReadAllText(RepoFile("deploy", "compose.yaml"));

    // Replaces the one occurrence of oldText; a mutation that matched nothing (or several places) would test nothing.
    private static string Mutate(string text, string oldText, string newText)
    {
        int first = text.IndexOf(oldText, StringComparison.Ordinal);
        first.ShouldBeGreaterThanOrEqualTo(0, $"the mutation target is not in compose.yaml: {oldText}");
        text.IndexOf(oldText, first + 1, StringComparison.Ordinal).ShouldBe(-1, $"the mutation target occurs more than once: {oldText}");
        return text.Replace(oldText, newText, StringComparison.Ordinal);
    }

    // Lines of every compose file, script and Dockerfile under deploy/, without full-line comments (which may explain
    // what is forbidden).
    private static IEnumerable<(string File, int Number, string Line)> ExecutableLines()
    {
        string deploy = RepoFile("deploy");
        foreach (string path in Directory.EnumerateFiles(deploy, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(path);
            if (!ScriptExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && !name.StartsWith("Dockerfile", StringComparison.Ordinal))
            {
                continue;
            }

            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].TrimStart().StartsWith('#', StringComparison.Ordinal))
                {
                    yield return (Path.GetRelativePath(deploy, path), i + 1, lines[i]);
                }
            }
        }
    }

    private static string RepoFile(params string[] relativePath)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "All.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine([directory?.FullName ?? throw new InvalidOperationException("The repository root (All.slnx) was not found above the test output."), .. relativePath]);
    }
}
