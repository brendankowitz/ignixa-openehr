// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;

namespace Ignixa.OpenEhr.RepoGuards.Tests;

/// <summary>
/// The Visual Studio template ignores <c>*.opt</c> (VS 6 workspace options), but openEHR operational
/// templates (OPTs) are committed fixtures. <c>.gitignore</c> must re-include them under the fixture
/// roots, otherwise <c>git add</c> silently skips them, while a root-level <c>*.opt</c> stays ignored.
/// </summary>
/// <remarks>
/// Asks the real git against the real <c>.gitignore</c>. The paths do not exist and <c>--no-index</c>
/// is used so neither the working tree nor already-tracked files can mask a missing exception.
/// </remarks>
public class GitIgnoreOptTests
{
    [Theory]
    [InlineData("vendor/specifications-CNF/valid_templates/template.opt")]
    [InlineData("test/Ignixa.OpenEhr.Templates.Tests/TestData/template.opt")]
    [InlineData("deploy/templates/template.opt")]
    public void GivenOptUnderAFixtureRoot_WhenCheckingIgnore_ThenItIsNotIgnored(string path)
    {
        var (result, rule) = CheckIgnore(path);

        result.ShouldBe(IgnoreResult.NotIgnored, $"{path} must be committable but matched: {rule}");
    }

    [Theory]
    [InlineData("test/X.Tests/bin/template.opt")]
    [InlineData("test/packages/template.opt")]
    public void GivenOptUnderBinOrPackagesInAFixtureRoot_WhenCheckingIgnore_ThenItIsStillIgnored(string path)
    {
        // The *.opt exceptions must come before the bin/ and packages/ rules, otherwise they would
        // re-include build output and restored packages that those later rules mean to ignore.
        var (result, rule) = CheckIgnore(path);

        result.ShouldBe(IgnoreResult.Ignored, $"{path} is build output or a restored package and must stay ignored but matched: {rule}");
    }

    [Fact]
    public void GivenOptUnderPackagesBuild_WhenCheckingIgnore_ThenItIsNotIgnored()
    {
        // packages/build is the deliberate MSBuild-target exception to the packages/ rule.
        var (result, rule) = CheckIgnore("test/packages/build/template.opt");

        result.ShouldBe(IgnoreResult.NotIgnored, $"packages/build is intentionally committable but matched: {rule}");
    }

    [Fact]
    public void GivenOptAtTheRepoRoot_WhenCheckingIgnore_ThenItIsStillIgnored()
    {
        var (result, rule) = CheckIgnore("Workspace.opt");

        result.ShouldBe(IgnoreResult.Ignored, $"Visual Studio 6 *.opt intent must be retained but matched: {rule}");
    }

    private enum IgnoreResult
    {
        Ignored,
        NotIgnored,
    }

    private static (IgnoreResult Result, string Rule) CheckIgnore(string path)
    {
        // Exit 0: ignored. Exit 1: not ignored. Anything higher (git uses 128) is a git failure, never
        // a verdict. --verbose is not used for the verdict: it exits 0 even when a "!" rule matched.
        var verdict = RunGit("check-ignore", "--no-index", "--", path);
        var result = verdict.ExitCode switch
        {
            0 => IgnoreResult.Ignored,
            1 => IgnoreResult.NotIgnored,
            _ => throw GitFailed(verdict, path),
        };

        // Second call only to name the deciding .gitignore rule (including "!" re-includes) in failures.
        var explanation = RunGit("check-ignore", "--no-index", "--verbose", "--", path);
        if (explanation.ExitCode > 1)
        {
            throw GitFailed(explanation, path);
        }

        return (result, explanation.Output.Length == 0 ? "no .gitignore rule" : explanation.Output);
    }

    private static InvalidOperationException GitFailed((int ExitCode, string Output, string Error) run, string path) =>
        new($"git check-ignore failed with exit code {run.ExitCode} for '{path}'. stdout: '{run.Output}' stderr: '{run.Error}'");

    private static (int ExitCode, string Output, string Error) RunGit(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = RepoRoot.Find(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        // ArgumentList passes each argument verbatim (no shell, no quoting); callers put "--" before
        // the path so it can never be parsed as an option.
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git.");

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"git {string.Join(' ', arguments)} did not finish within 30 seconds.");
        }

        process.WaitForExit(); // flush the redirected streams
        return (process.ExitCode, stdout.GetAwaiter().GetResult().Trim(), stderr.GetAwaiter().GetResult().Trim());
    }
}
