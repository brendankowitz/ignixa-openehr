// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Xml.Linq;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The Dockerfile restores before it copies the sources, from the project files it copies first; a project in the Web
/// project's reference closure that is not among them is never restored, and the image build fails only at publish. This
/// reads the committed files and needs no stack, so it is not an E2E test and runs in CI.
/// </summary>
public sealed class DeployDockerRestoreLayerTests
{
    private const string WebProject = "src/Application/Ignixa.OpenEhr.Web/Ignixa.OpenEhr.Web.csproj";

    [Fact]
    public void GivenTheWebProjectsReferenceClosure_WhenReadTheDockerfile_ThenEachProjectFileIsCopiedBeforeTheRestore()
    {
        IReadOnlyList<string> instructions = DockerfileInstructions.Parse(File.ReadAllText(RepoFile("deploy/Dockerfile")));
        int restore = instructions.ToList().FindIndex(instruction => instruction.StartsWith("RUN dotnet restore " + WebProject, StringComparison.Ordinal));
        restore.ShouldBeGreaterThanOrEqualTo(0, "the Dockerfile restores the Web project");
        string[] copiedBeforeRestore = [.. instructions.Take(restore)];

        string[] missing = [.. Closure(WebProject)
            .Select(project => $"COPY {project} {project[..(project.LastIndexOf('/', StringComparison.Ordinal) + 1)]}")
            .Where(copy => !copiedBeforeRestore.Contains(copy, StringComparer.Ordinal))];

        missing.ShouldBeEmpty("each project the Web project builds needs its project file copied before the restore");
    }

    // The repository-relative paths (with '/') of the project and every project it references, transitively.
    private static SortedSet<string> Closure(string project)
    {
        SortedSet<string> found = new(StringComparer.Ordinal);
        Stack<string> pending = new([project]);
        while (pending.TryPop(out string? next))
        {
            if (!found.Add(next))
            {
                continue;
            }

            string directory = Path.GetDirectoryName(RepoFile(next))!;
            foreach (XAttribute include in XDocument.Load(RepoFile(next)).Descendants("ProjectReference").Attributes("Include"))
            {
                string referencePath = include.Value.Replace('\\', Path.DirectorySeparatorChar);
                pending.Push(Path.GetRelativePath(RepoFile(string.Empty), Path.GetFullPath(Path.Combine(directory, referencePath))).Replace('\\', '/'));
            }
        }

        return found;
    }

    private static string RepoFile(string relativePath)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "All.slnx")))
        {
            directory = directory.Parent;
        }

        string root = directory?.FullName ?? throw new InvalidOperationException("The repository root (All.slnx) was not found above the test output.");
        return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
    }
}
