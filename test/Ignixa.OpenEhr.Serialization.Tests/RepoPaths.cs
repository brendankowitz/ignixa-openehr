// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>The repository root, for tests that inventory vendored source files rather than their copies in the output.</summary>
internal static class RepoPaths
{
    private static readonly Lazy<string> RootDirectory = new(Find);

    public static string Root => RootDirectory.Value;

    private static string Find() => RepoRootFromBuild() ?? WalkUpToSolution();

    /// <summary>The repository root the csproj recorded at build time; it survives output outside the repository (<c>--artifacts-path</c>).</summary>
    private static string? RepoRootFromBuild() =>
        typeof(RepoPaths).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "RepoRoot")?.Value is { } root && File.Exists(Path.Combine(root, "All.slnx"))
            ? root
            : null;

    private static string WalkUpToSolution()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "All.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("All.slnx was not found in the RepoRoot assembly metadata or in any parent of " + AppContext.BaseDirectory);
    }
}
