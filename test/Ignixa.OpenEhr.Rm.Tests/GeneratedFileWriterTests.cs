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

        GeneratedFileWriter.Write(_root, files).ShouldBe(new GeneratedFileWriteResult(Written: 1, StaleDeleted: 2));

        OnDisk().ShouldBe(["DataTypes/DvQuantity.g.cs"]);
        File.ReadAllText(Path.Combine(_root, "DataTypes", "DvQuantity.g.cs")).ShouldBe("new\n");
        GeneratedFileWriter.Write(_root, files).ShouldBe(new GeneratedFileWriteResult(Written: 1, StaleDeleted: 0));
        OnDisk().ShouldBe(["DataTypes/DvQuantity.g.cs"]);
    }

    [Fact]
    public void GivenStaleFileWithUpperCaseExtension_WhenWritten_ThenItIsDeleted()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Common"));
        File.WriteAllText(Path.Combine(_root, "Common", "Legacy.CS"), "stale");
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { ["Common/Link.g.cs"] = "link\n" };

        GeneratedFileWriter.Write(_root, files).ShouldBe(new GeneratedFileWriteResult(Written: 1, StaleDeleted: 1));

        OnDisk().ShouldBe(["Common/Link.g.cs"]);
    }

    [Fact]
    public void GivenGeneratedPathsDifferingOnlyByCase_WhenWritten_ThenNothingIsTouchedAndItFails()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Keep.cs"), "keep");
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DataTypes/A.g.cs"] = "a\n",
            ["datatypes/B.g.cs"] = "b\n",
        };

        Should.Throw<InvalidOperationException>(() => GeneratedFileWriter.Write(_root, files));

        OnDisk().ShouldBe(["Keep.cs"]);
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
