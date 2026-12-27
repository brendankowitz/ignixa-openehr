// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Copying <c>deploy/.env.example</c> and starting the stack must not provision SQL Server with a password that ships in
/// the repository. These read the committed files and need no stack, so they are not E2E tests and run in CI.
/// </summary>
public sealed partial class DeployEnvExampleTests
{
    private const string PasswordVariable = "MSSQL_SA_PASSWORD";
    private const string PurgeKeyVariable = "OPENEHR_PURGE_KEY_MATERIAL";

    [Fact]
    public void GivenEnvExample_WhenReadSaPassword_ThenItIsEmptySoTheOperatorMustChooseOne()
    {
        string[] assignments = [.. File.ReadAllLines(RepoFile("deploy", ".env.example")).Where(line => line.StartsWith(PasswordVariable + "=", StringComparison.Ordinal))];

        assignments.ShouldHaveSingleItem().Trim().ShouldBe(PasswordVariable + "=");
    }

    [Fact]
    public void GivenCompose_WhenReadSaPasswordInterpolation_ThenAnEmptyValueIsRefused()
    {
        string compose = File.ReadAllText(RepoFile("deploy", "compose.yaml"));

        compose.ShouldContain("${" + PasswordVariable + ":?");
        compose.ShouldNotContain("${" + PasswordVariable + ":-");
    }

    [Theory]
    [InlineData("FHIR_HTTP_PORT", "18081")]
    [InlineData("IGNIXA_FHIR_SQL_DATABASE", "IgnixaFhir")]
    public void GivenEnvExample_WhenReadFhirServiceVariable_ThenItIsSetToTheComposeDefault(string variable, string composeDefault)
    {
        string compose = File.ReadAllText(RepoFile("deploy", "compose.yaml"));

        compose.ShouldContain("${" + variable + ":-" + composeDefault + "}", Case.Sensitive);
        ExampleAssignments().ShouldContain(variable + "=" + composeDefault);
    }

    // A compose default that .env.example does not document, or documents with another value, would make the example
    // describe a stack other than the one that starts. Commented-out assignments (#NAME=value) count as documented.
    [Theory]
    [InlineData("compose.yaml")]
    [InlineData("compose.purge.yaml")]
    public void GivenCompose_WhenReadDefaultedVariables_ThenEnvExampleDocumentsEachWithTheSameDefault(string composeFile)
    {
        string compose = File.ReadAllText(RepoFile("deploy", composeFile));
        string[] defaults = [.. DefaultedVariable().Matches(compose).Select(match => match.Groups["name"].Value + "=" + match.Groups["default"].Value).Distinct()];

        defaults.ShouldNotBeEmpty();
        defaults.Except(ExampleAssignments()).ShouldBeEmpty();
    }

    // The purge key's material is a secret like the password: the example ships none and the overlay refuses to start without one.
    [Fact]
    public void GivenPurgeOverlay_WhenReadKeyMaterial_ThenTheExampleIsEmptyAndAnEmptyValueIsRefused()
    {
        string overlay = File.ReadAllText(RepoFile("deploy", "compose.purge.yaml"));

        overlay.ShouldContain("${" + PurgeKeyVariable + ":?");
        overlay.ShouldNotContain("${" + PurgeKeyVariable + ":-");
        File.ReadAllLines(RepoFile("deploy", ".env.example"))
            .Where(line => line.TrimStart('#').StartsWith(PurgeKeyVariable + "=", StringComparison.Ordinal))
            .ShouldHaveSingleItem().Trim().ShouldBe(PurgeKeyVariable + "=");
    }

    [GeneratedRegex(@"(?<!\$)\$\{(?<name>[A-Z][A-Z0-9_]*):-(?<default>[^}]*)\}")]
    private static partial Regex DefaultedVariable();

    private static IEnumerable<string> ExampleAssignments()
        => File.ReadAllLines(RepoFile("deploy", ".env.example")).Select(line => line.Trim().TrimStart('#'));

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
