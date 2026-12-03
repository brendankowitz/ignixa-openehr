// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator;

/// <summary>
/// <c>dotnet run --project codegen/Ignixa.OpenEhr.Rm.Generator -- [&lt;bmmDir&gt; [&lt;outDir&gt;]]</c>.
/// Defaults are <c>vendor/openehr-bmm</c> and <c>src/Core/Ignixa.OpenEhr.Rm/Generated</c> under the
/// repository root (the nearest ancestor of the tool's binaries holding <c>All.slnx</c>).
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length > 2)
        {
            Console.Error.WriteLine("Usage: dotnet run --project codegen/Ignixa.OpenEhr.Rm.Generator -- [<bmmDir> [<outDir>]]");
            return 2;
        }

        var bmmDirectory = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(FindRepoRoot(), "vendor", "openehr-bmm");
        var outputDirectory = args.Length > 1
            ? Path.GetFullPath(args[1])
            : Path.Combine(FindRepoRoot(), "src", "Core", "Ignixa.OpenEhr.Rm", "Generated");

        var files = RmCodeGenerator.Generate(bmmDirectory);
        var result = GeneratedFileWriter.Write(outputDirectory, files);
        Console.WriteLine(
            $"{files.Count} files for {outputDirectory}: {result.Written} written, {result.Unchanged} unchanged, {result.Deleted} stale deleted.");
        return 0;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "All.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException($"No All.slnx in any ancestor of {AppContext.BaseDirectory}; pass <bmmDir> and <outDir> explicitly.");
    }
}
