// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Projects under <c>src/</c> link vendored files (for example the FHIR Connect schemas, embedded as resources) from
/// <c>vendor/</c> by wildcard. A wildcard that matches nothing is not a build error, so a Docker build context without
/// those files builds an image that fails only at run time. These read the committed files and need no stack, so they
/// are not E2E tests and run in CI.
/// </summary>
public sealed partial class DeployDockerBuildContextTests
{
    // The folder below vendor/ of an item a project links, such as fhirconnect-spec\schemas from
    // Include="$(MSBuildThisFileDirectory)..\..\..\vendor\fhirconnect-spec\schemas\*.schema.json".
    [GeneratedRegex(@"Include=""[^""]*?[\\/]vendor[\\/](?<folder>[^""*]+?)[\\/][^""\\/]*""")]
    private static partial Regex VendoredItem();

    [Fact]
    public void GivenSrcProjects_WhenTheyLinkVendoredFiles_ThenTheDockerBuildLetsInAndCopiesEachFolder()
    {
        string[] folders = [.. VendoredFolders()];
        string dockerfile = File.ReadAllText(RepoFile("deploy", "Dockerfile"));
        string[] ignoreRules = File.ReadAllLines(RepoFile("deploy", "Dockerfile.dockerignore"));

        folders.ShouldNotBeEmpty("the FhirConnect project embeds the vendored FHIR Connect schemas");
        foreach (string folder in folders)
        {
            ignoreRules.ShouldContain(rule => rule.StartsWith($"!vendor/{folder}/", StringComparison.Ordinal), $"vendor/{folder} is not let into the build context");
            dockerfile.ShouldContain($"COPY vendor/{folder}/ vendor/{folder}/", Case.Sensitive);
        }
    }

    private static IEnumerable<string> VendoredFolders()
        => Directory.EnumerateFiles(RepoFile("src"), "*.csproj", SearchOption.AllDirectories)
            .SelectMany(project => VendoredItem().Matches(File.ReadAllText(project)))
            .Select(match => match.Groups["folder"].Value.Replace('\\', '/'))
            .Distinct(StringComparer.Ordinal);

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
