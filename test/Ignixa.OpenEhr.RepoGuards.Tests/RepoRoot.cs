// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

/// <summary>
/// Locates the repository root by walking up from a start directory. Repo guards assert properties
/// of the source tree, so they all need it.
/// </summary>
/// <remarks>
/// <c>.git</c> may be a directory or, in a worktree, a file holding a <c>gitdir:</c> pointer. A
/// directory-only check would walk past a worktree root to an enclosing checkout and silently
/// assert every guard against the wrong tree.
/// </remarks>
internal static class RepoRoot
{
    public static string Find() => Find(AppContext.BaseDirectory);

    public static string Find(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            var marker = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(marker) || File.Exists(marker))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not find repo root: no .git file or directory in any ancestor of {startDirectory}");
    }
}
