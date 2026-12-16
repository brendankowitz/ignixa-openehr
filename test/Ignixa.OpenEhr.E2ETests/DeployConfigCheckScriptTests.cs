// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Runs the <c>config-check</c> script of <c>deploy/compose.yaml</c> itself (taken from the file, with compose's
/// <c>$$</c> escape undone) under bash with test values, so the guard is the script's behaviour rather than its spelling.
/// They need no stack, so they are not E2E tests and run in CI; they skip only where there is no bash 4 or later
/// (<see cref="Bash"/>). The structural guard in <see cref="DeployFhirServiceTests"/> still runs there.
/// </summary>
public sealed class DeployConfigCheckScriptTests
{
    private const string OpenEhrVariable = "OPENEHR_SQL_DATABASE";
    private const string FhirVariable = "IGNIXA_FHIR_SQL_DATABASE";
    private const string OpenEhrDefault = "IgnixaOpenEhr";

    // Passes config-check's password rules. Not a credential: config-check only validates it and starts nothing.
    private const string ValidPassword = "config-check-Test1";

    private static readonly string[] InvalidNames = ["a;DROP", "1abc", "x]y", "", "a" + new string('b', 64)];

    public static TheoryData<string, string> InvalidNameCases()
    {
        var cases = new TheoryData<string, string>();
        foreach (string variable in new[] { OpenEhrVariable, FhirVariable })
        {
            foreach (string name in InvalidNames)
            {
                cases.Add(variable, name);
            }
        }

        return cases;
    }

    [BashTheory]
    [MemberData(nameof(InvalidNameCases))]
    public void GivenAnInvalidDatabaseName_WhenConfigCheckRuns_ThenItFailsNamingTheVariableButNotTheValue(string variable, string name)
    {
        (int exitCode, string output) = RunConfigCheck(variable, name);

        exitCode.ShouldNotBe(0);
        output.ShouldContain(variable + " is invalid", Case.Sensitive);
        if (name.Length > 0)
        {
            output.ShouldNotContain(name);
        }
    }

    [BashTheory]
    [InlineData(OpenEhrDefault)]
    [InlineData("IGNIXAOPENEHR")]
    [InlineData("ignixaopenehr")]
    public void GivenTheFhirDatabaseIsTheOpenEhrOneIgnoringCase_WhenConfigCheckRuns_ThenItFailsWithoutEchoingTheName(string name)
    {
        (int exitCode, string output) = RunConfigCheck(FhirVariable, name);

        exitCode.ShouldNotBe(0);
        output.ShouldContain("must name different databases", Case.Sensitive);
        output.ShouldNotContain(OpenEhrDefault);
    }

    [BashTheory]
    [InlineData(FhirVariable, "IgnixaFhir")]
    [InlineData(FhirVariable, "a")]
    [InlineData(FhirVariable, "Fhir_2")]
    [InlineData(FhirVariable, "IgnixaOpenEhr2")]
    [InlineData(OpenEhrVariable, "Open_Ehr")]
    public void GivenValidDatabaseNames_WhenConfigCheckRuns_ThenItSucceedsSilently(string variable, string name)
    {
        RunConfigCheck(variable, name).ShouldBe((0, string.Empty));
    }

    [BashTheory]
    [InlineData(OpenEhrVariable)]
    [InlineData(FhirVariable)]
    public void GivenADatabaseNameOfSixtyFourCharacters_WhenConfigCheckRuns_ThenItSucceeds(string variable)
    {
        RunConfigCheck(variable, "a" + new string('b', 63)).ExitCode.ShouldBe(0);
    }

    // The defaults (as in compose.yaml) with one variable replaced.
    private static (int ExitCode, string Output) RunConfigCheck(string variable, string value)
    {
        var environment = new Dictionary<string, string>
        {
            ["MSSQL_SA_PASSWORD"] = ValidPassword,
            [OpenEhrVariable] = OpenEhrDefault,
            [FhirVariable] = "IgnixaFhir",
        };
        environment[variable] = value;
        return Bash.Run(Script(), environment);
    }

    // The literal block of config-check's `command:` (`- |`), dedented, as the container's shell receives it.
    private static string Script()
    {
        string[] lines = File.ReadAllText(RepoFile("deploy", "compose.yaml")).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int service = Array.FindIndex(lines, line => line.TrimEnd() == "  config-check:");
        service.ShouldBeGreaterThanOrEqualTo(0, "the config-check service was not found");
        int command = Array.FindIndex(lines, service, line => line.TrimEnd() == "    command:");
        command.ShouldBeGreaterThan(service, "config-check has no command");
        lines[command + 1].Trim().ShouldBe("- |", "config-check's command is one literal block");

        int indicator = Indent(lines[command + 1]);
        string[] block = [.. lines.Skip(command + 2).TakeWhile(line => line.Trim().Length == 0 || Indent(line) > indicator)];
        int indent = block.Where(line => line.Trim().Length > 0).Min(Indent);
        string script = string.Join('\n', block.Select(line => line.Length >= indent ? line[indent..] : string.Empty)) + "\n";

        // Compose turns $$ into $ when it interpolates the file; the script has no other $ (it would be interpolated).
        return script.Replace("$$", "$", StringComparison.Ordinal);
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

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
