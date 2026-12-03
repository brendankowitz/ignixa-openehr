// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

/// <summary>Enumerates project files the way the rules need them: authored files only, stable order.</summary>
internal static class ProjectFiles
{
    private static readonly char[] DirectorySeparators = ['/', '\\'];

    /// <summary>
    /// Returns the '/'-separated, repo-relative paths of every <c>*.csproj</c> under
    /// <paramref name="topLevelDirectory"/>, ordinally sorted, excluding anything beneath a
    /// <c>bin</c> or <c>obj</c> directory (build output is not authored source).
    /// </summary>
    public static IReadOnlyList<string> Under(string repoRoot, string topLevelDirectory)
    {
        var directory = Path.Combine(repoRoot, topLevelDirectory);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(repoRoot, file).Replace('\\', '/'))
            .Where(relative => !relative.Split(DirectorySeparators).Any(IsBuildOutput))
            .OrderBy(relative => relative, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsBuildOutput(string segment) =>
        segment.Equals("bin", StringComparison.OrdinalIgnoreCase) || segment.Equals("obj", StringComparison.OrdinalIgnoreCase);
}
