// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>Locates repository inputs and outputs of the RM generator from the test output directory.</summary>
internal static class RepoPaths
{
    public static string Root { get; } = FindRoot(AppContext.BaseDirectory);

    public static string BmmDirectory => Path.Combine(Root, "vendor", "openehr-bmm");

    public static string RmBmmFile => Path.Combine(BmmDirectory, "openehr_rm_1.1.0.bmm.json");

    public static string GeneratedDirectory => Path.Combine(Root, "src", "Core", "Ignixa.OpenEhr.Rm", "Generated");

    private static string FindRoot(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "All.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException($"Could not find the repo root: no All.slnx in any ancestor of {startDirectory}");
    }
}
