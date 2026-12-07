// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// The size listed for a file can differ from what opening it yields (a symlink lists its own size, a file can grow
/// after listing). Reading is therefore bounded by the limit too, not only checked against the listed size.
/// </summary>
public sealed class DirectoryReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fhirconnect-tests-" + Guid.NewGuid().ToString("N"));

    public DirectoryReaderTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void GivenFileThatGrewPastTheLimitAfterListing_WhenReading_ThenReadingStopsAtTheLimitWithYamlLimit()
    {
        var path = Path.Combine(_root, "grows.yml");
        File.WriteAllText(path, "# small\n");
        var listed = new FileInfo(path);
        listed.Length.ShouldBe(8);
        File.WriteAllText(path, new string('#', 5_000));

        var result = DirectoryReader.Read(new DirectoryInfo(_root), new DirectoryEntry("grows.yml", listed), new FhirConnectLoadOptions { MaxFileBytes = 300 });

        var issue = result.SingleIssue();
        (issue.Code, issue.File, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.YamlLimit, "grows.yml", 1, 1));
        issue.Message.ShouldContain("more than 300 bytes");
    }

    [Fact]
    public void GivenFileRemovedAfterListing_WhenReading_ThenFatalFileUnreadableWithItsRelativePath()
    {
        var path = Path.Combine(_root, "gone.yml");
        File.WriteAllText(path, "# soon gone\n");
        var listed = new FileInfo(path);
        listed.Length.ShouldBe(12);
        File.Delete(path);

        var issue = DirectoryReader.Read(new DirectoryInfo(_root), new DirectoryEntry("gone.yml", listed), new FhirConnectLoadOptions()).SingleIssue();

        (issue.Code, issue.File).ShouldBe((FhirConnectIssueCodes.FileUnreadable, "gone.yml"));
    }

    [Fact]
    public void GivenFileSystemRoot_WhenCheckingContainment_ThenAnOrdinaryDescendantIsUnderIt()
    {
        // C:\ on Windows, / elsewhere: the root already ends with a separator.
        var volumeRoot = Path.GetPathRoot(Path.GetTempPath())!;

        DirectoryReader.IsUnder(volumeRoot, Path.Combine(volumeRoot, "ordinary.yml")).ShouldBeTrue();
        DirectoryReader.IsUnder(volumeRoot, Path.Combine(volumeRoot, "maps", "nested.yml")).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public void GivenDirectoryWithOrWithoutTrailingSeparator_WhenCheckingContainment_ThenDescendantsOnlyAreUnderIt(string trailing)
    {
        var root = _root + trailing.Replace('/', Path.DirectorySeparatorChar);

        DirectoryReader.IsUnder(root, Path.Combine(_root, "a.yml")).ShouldBeTrue();
        DirectoryReader.IsUnder(root, Path.Combine(_root, "sub", "b.yml")).ShouldBeTrue();
        DirectoryReader.IsUnder(root, _root + "-sibling" + Path.DirectorySeparatorChar + "c.yml").ShouldBeFalse();
        DirectoryReader.IsUnder(root, Path.Combine(Path.GetDirectoryName(_root)!, "d.yml")).ShouldBeFalse();
    }

    [Fact]
    public void GivenFileWithUtf8ByteOrderMark_WhenReading_ThenTheMarkIsNotPartOfTheText()
    {
        var path = Path.Combine(_root, "bom.yml");
        File.WriteAllText(path, MappingFiles.ModelFile("OBSERVATION.m", string.Empty).Content, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var result = DirectoryReader.Read(new DirectoryInfo(_root), new DirectoryEntry("bom.yml", new FileInfo(path)), new FhirConnectLoadOptions());

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldNotBeNull().Metadata.Name.ShouldBe("OBSERVATION.m");
    }
}
