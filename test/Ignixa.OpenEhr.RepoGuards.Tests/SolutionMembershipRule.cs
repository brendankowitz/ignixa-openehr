// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;

namespace Ignixa.OpenEhr.RepoGuards.Tests;

/// <summary>
/// Every <c>*.csproj</c> under <c>src/</c>, <c>test/</c> and <c>codegen/</c> must be listed in
/// <c>All.slnx</c>, so <c>dotnet build All.slnx</c> and <c>dotnet test All.slnx</c> (and CI) cover
/// the whole repository.
/// </summary>
internal static class SolutionMembershipRule
{
    public const string SolutionFile = "All.slnx";

    private static readonly string[] TrackedDirectories = ["src", "test", "codegen"];

    /// <summary>Returns one message per violation; an empty list means the tree complies.</summary>
    public static IReadOnlyList<string> Check(string repoRoot)
    {
        var solutionPath = Path.Combine(repoRoot, SolutionFile);
        if (!File.Exists(solutionPath))
        {
            return [$"{SolutionFile} is missing"];
        }

        var listed = XDocument.Load(solutionPath)
            .Descendants("Project")
            .Select(project => (string?)project.Attribute("Path"))
            .OfType<string>()
            .Select(path => path.Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        return TrackedDirectories
            .SelectMany(directory => ProjectFiles.Under(repoRoot, directory))
            .Where(project => !listed.Contains(project))
            .Select(project => $"{project} is not listed in {SolutionFile}")
            .ToList();
    }
}
