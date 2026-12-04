// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// The loaded directory may itself be a link; below it, links (symbolic links, junctions, other reparse points) are
/// never followed, so loading cannot read outside the tree or loop.
/// </summary>
public sealed class LinkedPathTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "fhirconnect-links-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly string _outside;

    public LinkedPathTests()
    {
        _root = Path.Combine(_base, "root");
        _outside = Path.Combine(_base, "outside");
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_root, "own.yml"), MappingFiles.ModelFile("OBSERVATION.own", string.Empty).Content);
        File.WriteAllText(Path.Combine(_outside, "m.yml"), MappingFiles.ModelFile("OBSERVATION.outside", string.Empty).Content);
    }

    public void Dispose() => Directory.Delete(_base, recursive: true);

    [LinkFact]
    public void GivenLinkedDirectoryPointingOutsideTheTree_WhenLoading_ThenItIsNotFollowedAndIsReported()
    {
        FileSystemLinks.CreateDirectoryLink(Path.Combine(_root, "linked"), _outside);

        var result = FhirConnectRepository.LoadDirectory(_root);

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.File, issue.Line, issue.Column, issue.Pointer)
            .ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedPath, "linked", 1, 1, string.Empty));
        result.Repository.Models.Keys.ShouldBe(["OBSERVATION.own"]);
    }

    [LinkFact]
    public void GivenLinkedDirectoryPointingBackToTheRoot_WhenLoading_ThenNoLoopAndEachFileLoadsOnce()
    {
        FileSystemLinks.CreateDirectoryLink(Path.Combine(_root, "loop"), _root);

        var result = FhirConnectRepository.LoadDirectory(_root);

        result.Issues.Select(i => (i.Code, i.File)).ShouldBe([(FhirConnectIssueCodes.UnsupportedPath, "loop")]);
        result.Repository.Models.Keys.ShouldBe(["OBSERVATION.own"]);
    }

    [LinkFact(fileLink: true)]
    public void GivenLinkedYamlFile_WhenLoading_ThenItIsNotReadAndIsReported()
    {
        FileSystemLinks.CreateFileLink(Path.Combine(_root, "sub-m.yml"), Path.Combine(_outside, "m.yml"));

        var result = FhirConnectRepository.LoadDirectory(_root);

        result.Issues.Select(i => (i.Code, i.File)).ShouldBe([(FhirConnectIssueCodes.UnsupportedPath, "sub-m.yml")]);
        result.Repository.Models.Keys.ShouldBe(["OBSERVATION.own"]);
    }

    [LinkFact]
    public void GivenRootThatIsALink_WhenLoading_ThenTheLinkIsResolvedOnceAndPathsAreRelativeToIt()
    {
        var linkedRoot = Path.Combine(_outside, "root-link");
        FileSystemLinks.CreateDirectoryLink(linkedRoot, _root);
        Directory.CreateDirectory(Path.Combine(_root, "nested"));
        File.WriteAllText(Path.Combine(_root, "nested", "n.yml"), MappingFiles.ModelFile("OBSERVATION.nested", string.Empty).Content);

        var result = FhirConnectRepository.LoadDirectory(linkedRoot);

        result.Issues.ShouldBeEmpty();
        result.Repository.Models.Values.Select(m => m.Location.File).ShouldBe(["own.yml", "nested/n.yml"], ignoreOrder: true);
    }

    [LinkFact]
    public void GivenExactlyMaxFilesYamlFilesAndALink_WhenLoading_ThenAllFilesLoadAndTheLinkIsStillReported()
    {
        File.WriteAllText(Path.Combine(_root, "second.yml"), MappingFiles.ModelFile("OBSERVATION.second", string.Empty).Content);
        FileSystemLinks.CreateDirectoryLink(Path.Combine(_root, "linked-notes"), _outside);

        var result = FhirConnectRepository.LoadDirectory(_root, new FhirConnectLoadOptions { MaxFiles = 2 });

        result.Issues.Select(i => (i.Code, i.File)).ShouldBe([(FhirConnectIssueCodes.UnsupportedPath, "linked-notes")]);
        result.Repository.Models.Keys.ShouldBe(["OBSERVATION.own", "OBSERVATION.second"]);
    }

    [LinkFact]
    public void GivenMoreLinksThanMaxFiles_WhenLoading_ThenNothingLoadedAndOneFatalLimitIssueAboutLinks()
    {
        FileSystemLinks.CreateDirectoryLink(Path.Combine(_root, "link-a"), _outside);
        FileSystemLinks.CreateDirectoryLink(Path.Combine(_root, "link-b"), _outside);

        var result = FhirConnectRepository.LoadDirectory(_root, new FhirConnectLoadOptions { MaxFiles = 1 });

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.File).ShouldBe((FhirConnectIssueCodes.YamlLimit, _root));
        issue.Message.ShouldContain("links");
        result.Repository.Models.ShouldBeEmpty();
    }

    [Fact]
    public void GivenListedEntryOutsideTheRoot_WhenReading_ThenRejectedAsUnsupportedPathWithoutReading()
    {
        var root = new DirectoryInfo(Path.Combine(_base, "root"));
        var outsideFile = new FileInfo(Path.Combine(_outside, "m.yml"));

        var result = DirectoryReader.Read(root, new DirectoryEntry("../outside/m.yml", outsideFile), new FhirConnectLoadOptions());

        var issue = result.SingleIssue();
        (issue.Code, issue.File).ShouldBe((FhirConnectIssueCodes.UnsupportedPath, "../outside/m.yml"));
    }
}
