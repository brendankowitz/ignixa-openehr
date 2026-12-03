// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator;

namespace Ignixa.OpenEhr.Rm.Tests;

public sealed class GeneratedFileWriterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rm-generator-writer-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void GivenExistingFileAndFolderWithDifferentCasing_WhenWritten_ThenExactlyTheGeneratedPathsRemain()
    {
        Directory.CreateDirectory(Path.Combine(_root, "datatypes"));
        File.WriteAllText(Path.Combine(_root, "datatypes", "dvquantity.G.cs"), "old");
        File.WriteAllText(Path.Combine(_root, "Stale.cs"), "stale");
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { ["DataTypes/DvQuantity.g.cs"] = "new\n" };

        GeneratedFileWriter.Write(_root, files);

        OnDisk().ShouldBe(["DataTypes/DvQuantity.g.cs"]);
        File.ReadAllText(Path.Combine(_root, "DataTypes", "DvQuantity.g.cs")).ShouldBe("new\n");
        GeneratedFileWriter.Write(_root, files).ShouldBe(new GeneratedFileWriteResult(Written: 0, Unchanged: 1, Deleted: 0));
        OnDisk().ShouldBe(["DataTypes/DvQuantity.g.cs"]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private List<string> OnDisk() =>
        [.. Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(_root, path).Replace('\\', '/'))];
}
