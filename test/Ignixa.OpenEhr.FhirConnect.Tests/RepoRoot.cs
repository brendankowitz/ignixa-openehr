// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// Locates the repository root (the vendored corpus lives under it) by walking up from the test binaries.
/// <c>.git</c> is a directory in a clone and a file in a worktree; both mark the root.
/// </summary>
internal static class RepoRoot
{
    public static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var marker = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(marker) || File.Exists(marker))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException($"Could not find repo root: no .git file or directory in any ancestor of {AppContext.BaseDirectory}");
    }

    /// <summary>Returns the absolute path of a repository-relative path written with <c>/</c> separators.</summary>
    public static string Combine(string relativePath) => Path.Combine([Find(), .. relativePath.Split('/')]);
}
