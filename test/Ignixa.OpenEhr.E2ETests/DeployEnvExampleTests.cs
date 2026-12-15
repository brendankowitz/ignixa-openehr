// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Copying <c>deploy/.env.example</c> and starting the stack must not provision SQL Server with a password that ships in
/// the repository. These read the committed files and need no stack, so they are not E2E tests and run in CI.
/// </summary>
public sealed class DeployEnvExampleTests
{
    private const string PasswordVariable = "MSSQL_SA_PASSWORD";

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
