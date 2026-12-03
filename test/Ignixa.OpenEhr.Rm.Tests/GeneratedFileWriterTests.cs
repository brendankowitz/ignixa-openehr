// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Ignixa.OpenEhr.Rm.Generator;

namespace Ignixa.OpenEhr.Rm.Tests;

public sealed class GeneratedFileWriterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rm-generator-writer-" + Guid.NewGuid().ToString("N"));

    private readonly string _outside = Path.Combine(Path.GetTempPath(), "rm-generator-outside-" + Guid.NewGuid().ToString("N"));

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

    [Fact]
    public void GivenFolderOnADestinationPathIsALinkOutsideTheRoot_WhenWritten_ThenItFailsAndNothingIsTouched()
    {
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_outside, "Victim.cs"), "victim");
        CreateDirectoryLink(Path.Combine(_root, "DataTypes"), _outside);
        File.WriteAllText(Path.Combine(_root, "Stale.cs"), "stale");
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { ["DataTypes/DvQuantity.g.cs"] = "new\n" };

        var exception = Should.Throw<IOException>(() => GeneratedFileWriter.Write(_root, files));

        exception.Message.ShouldContain(Path.Combine(_root, "DataTypes"));
        Directory.EnumerateFileSystemEntries(_outside).Select(Path.GetFileName).ShouldBe(["Victim.cs"]);
        File.Exists(Path.Combine(_root, "Stale.cs")).ShouldBeTrue();
    }

    [Fact]
    public void GivenOutputRootIsALink_WhenWritten_ThenItFailsAndNothingIsTouched()
    {
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_outside, "Victim.cs"), "victim");
        CreateDirectoryLink(_root, _outside);
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { ["DataTypes/DvQuantity.g.cs"] = "new\n" };

        Should.Throw<IOException>(() => GeneratedFileWriter.Write(_root, files));

        Directory.EnumerateFileSystemEntries(_outside).Select(Path.GetFileName).ShouldBe(["Victim.cs"]);
    }

    [Fact]
    public void GivenWrongCaseFolderHoldingNonGeneratedFile_WhenWritten_ThenItFailsBeforeAnyDeletionAndAsksForARename()
    {
        Directory.CreateDirectory(Path.Combine(_root, "datatypes"));
        File.WriteAllText(Path.Combine(_root, "datatypes", "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(_root, "datatypes", "Old.cs"), "old");
        File.WriteAllText(Path.Combine(_root, "Stale.cs"), "stale");
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { ["DataTypes/DvQuantity.g.cs"] = "new\n" };

        var exception = Should.Throw<IOException>(() => GeneratedFileWriter.Write(_root, files));

        exception.Message.ShouldContain("rename", Case.Insensitive);
        exception.Message.ShouldContain("DataTypes");
        OnDisk().Order(StringComparer.Ordinal).ShouldBe(["Stale.cs", "datatypes/Old.cs", "datatypes/keep.txt"]);
    }

    [Fact]
    public void GivenFileWhereAGeneratedFolderMustGo_WhenWritten_ThenItFailsBeforeTouchingExistingOutput()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Common"));
        File.WriteAllText(Path.Combine(_root, "Common", "Link.g.cs"), "old");
        File.WriteAllText(Path.Combine(_root, "DataTypes"), "blocker");
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Common/Link.g.cs"] = "new\n",
            ["DataTypes/DvQuantity.g.cs"] = "new\n",
        };

        var exception = Should.Throw<IOException>(() => GeneratedFileWriter.Write(_root, files));

        exception.Message.ShouldContain(Path.Combine(_root, "DataTypes"));
        File.ReadAllText(Path.Combine(_root, "Common", "Link.g.cs")).ShouldBe("old");
        File.ReadAllText(Path.Combine(_root, "DataTypes")).ShouldBe("blocker");
    }

    [Fact]
    public void GivenNonEmptyFolderWhereAGeneratedFileMustGo_WhenWritten_ThenItFailsBeforeTouchingExistingOutput()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Common", "Link.g.cs"));
        File.WriteAllText(Path.Combine(_root, "Common", "Link.g.cs", "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(_root, "Stale.cs"), "stale");
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { ["Common/Link.g.cs"] = "new\n" };

        var exception = Should.Throw<IOException>(() => GeneratedFileWriter.Write(_root, files));

        exception.Message.ShouldContain(Path.Combine(_root, "Common", "Link.g.cs"));
        OnDisk().Order(StringComparer.Ordinal).ShouldBe(["Common/Link.g.cs/keep.txt", "Stale.cs"]);
    }

    public void Dispose()
    {
        DeleteTree(_root);
        DeleteTree(_outside);
    }

    /// <summary>Deletes a folder tree, removing links as links, never by recursing into their targets.</summary>
    private static void DeleteTree(string path)
    {
        if (new DirectoryInfo(path).LinkTarget is not null)
        {
            Directory.Delete(path);
            return;
        }

        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(path, "*", new EnumerationOptions { AttributesToSkip = 0 }).ToList())
        {
            DeleteTree(directory);
        }

        foreach (var file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { AttributesToSkip = 0 }).ToList())
        {
            File.Delete(file);
        }

        Directory.Delete(path);
    }

    /// <summary>A directory link that needs no elevation: a junction on Windows, a symbolic link elsewhere.</summary>
    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var startInfo = new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        using var mklink = Process.Start(startInfo)!;
        mklink.StandardOutput.ReadToEnd();
        mklink.WaitForExit();
        mklink.ExitCode.ShouldBe(0, $"mklink /J {link} {target} failed");
    }

    private List<string> OnDisk() =>
        [
            .. Directory
                .EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Select(path => Path.GetRelativePath(_root, path).Replace('\\', '/')),
        ];
}
