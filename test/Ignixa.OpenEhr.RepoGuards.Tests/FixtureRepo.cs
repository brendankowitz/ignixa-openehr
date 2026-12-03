// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

/// <summary>
/// A throwaway repository tree under the system temp directory (never under bin/, so a killed run
/// cannot strand files inside the real tree). Tests describe the tree they need with
/// <see cref="Touch"/> and dispose it when done.
/// </summary>
internal sealed class FixtureRepo : IDisposable
{
    public FixtureRepo()
    {
        Root = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"repo-guards-{Guid.NewGuid():N}")).FullName;
    }

    public string Root { get; }

    /// <summary>Creates a file (and its directories) at a '/'-separated path relative to the root.</summary>
    public FixtureRepo Touch(string relativePath, string content = "x")
    {
        var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return this;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
