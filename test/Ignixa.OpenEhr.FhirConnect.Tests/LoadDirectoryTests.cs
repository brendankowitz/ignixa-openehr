// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>Loading every FHIR Connect file of a directory tree.</summary>
public sealed class LoadDirectoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fhirconnect-tests-" + Guid.NewGuid().ToString("N"));

    public LoadDirectoryTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void GivenNestedYamlFiles_WhenLoadingTheDirectory_ThenEveryYmlAndYamlFileIsLoadedInOrdinalOrderWithRelativeSlashPaths()
    {
        Write("b/a.yaml", "type: model\n");
        Write("a.yml", "type: model\n");
        Write("b/C.YML", "type: model\n");
        Write("b/B.yml", "type: model\n");
        Write("notes.md", "type: model\n");
        Write("b/c/data.json", "{}");

        var result = FhirConnectRepository.LoadDirectory(_root);

        // Ordinal, not file-system or culture order: upper case sorts before lower case.
        result.Issues.Select(i => i.File).Distinct().ShouldBe(["a.yml", "b/B.yml", "b/C.YML", "b/a.yaml"]);
    }

    [Fact]
    public void GivenValidMappingFiles_WhenLoadingTheDirectory_ThenContextResolves()
    {
        Write("models/m.yml", MappingFiles.ModelFile("OBSERVATION.m", string.Empty).Content);
        Write("m.context.yml", MappingFiles.ContextFile("C", "OBSERVATION.m", ["OBSERVATION.m"]).Content);

        var result = FhirConnectRepository.LoadDirectory(_root);

        result.Issues.ShouldBeEmpty();
        result.Repository.Contexts["C"].Start.Base.Location.File.ShouldBe("models/m.yml");
    }

    [Fact]
    public void GivenFileOverTheByteLimit_WhenLoadingTheDirectory_ThenReportedAsYamlLimitWithoutBeingRead()
    {
        Write("big.yml", new string('#', 400));
        Write("small.yml", MappingFiles.ModelFile("OBSERVATION.m", string.Empty).Content);
        var options = new FhirConnectLoadOptions { MaxFileBytes = 300 };

        // An exclusive handle makes any attempt to read the oversize file throw.
        using (new FileStream(Path.Combine(_root, "big.yml"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = FhirConnectRepository.LoadDirectory(_root, options);

            var issue = result.Issues.ShouldHaveSingleItem();
            (issue.Severity, issue.Code, issue.File, issue.Line, issue.Column, issue.Pointer)
                .ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.YamlLimit, "big.yml", 1, 1, string.Empty));
            issue.Message.ShouldContain("400");
            result.Repository.Models.Keys.ShouldBe(["OBSERVATION.m"]);
        }
    }

    [Fact]
    public void GivenMoreFilesThanTheLimit_WhenLoadingTheDirectory_ThenNothingLoadedAndOneFatalLimitIssue()
    {
        Write("a.yml", MappingFiles.ModelFile("OBSERVATION.a", string.Empty).Content);
        Write("b.yml", MappingFiles.ModelFile("OBSERVATION.b", string.Empty).Content);
        Write("c/c.yaml", MappingFiles.ModelFile("OBSERVATION.c", string.Empty).Content);

        var result = FhirConnectRepository.LoadDirectory(_root, new FhirConnectLoadOptions { MaxFiles = 2 });

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.File).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.YamlLimit, _root));
        issue.Message.ShouldContain("2");
        result.Repository.Models.ShouldBeEmpty();
    }

    [Fact]
    public void GivenExactlyTheFileLimit_WhenLoadingTheDirectory_ThenEveryFileIsLoaded()
    {
        Write("a.yml", MappingFiles.ModelFile("OBSERVATION.a", string.Empty).Content);
        Write("b.yml", MappingFiles.ModelFile("OBSERVATION.b", string.Empty).Content);

        var result = FhirConnectRepository.LoadDirectory(_root, new FhirConnectLoadOptions { MaxFiles = 2 });

        result.Issues.ShouldBeEmpty();
        result.Repository.Models.Keys.ShouldBe(["OBSERVATION.a", "OBSERVATION.b"]);
    }

    [Fact]
    public void GivenFileThatCannotBeOpened_WhenLoadingTheDirectory_ThenItIsReportedAndTheOtherFilesLoad()
    {
        Write("a.yml", MappingFiles.ModelFile("OBSERVATION.a", string.Empty).Content);
        Write("locked.yml", MappingFiles.ModelFile("OBSERVATION.locked", string.Empty).Content);

        using (new FileStream(Path.Combine(_root, "locked.yml"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = FhirConnectRepository.LoadDirectory(_root);

            var issue = result.Issues.ShouldHaveSingleItem();
            (issue.Severity, issue.Code, issue.File, issue.Line, issue.Column).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FileUnreadable, "locked.yml", 1, 1));
            result.Repository.Models.Keys.ShouldBe(["OBSERVATION.a"]);
        }
    }

    [Fact]
    public void GivenChildDirectoryThatCannotBeListed_WhenLoadingTheDirectory_ThenItIsReportedAndReadableSiblingsLoad()
    {
        Write("a.yml", MappingFiles.ModelFile("OBSERVATION.a", string.Empty).Content);
        Write("locked/b.yml", MappingFiles.ModelFile("OBSERVATION.b", string.Empty).Content);
        Write("open/nested/locked/d.yml", MappingFiles.ModelFile("OBSERVATION.d", string.Empty).Content);
        Write("open/c.yml", MappingFiles.ModelFile("OBSERVATION.c", string.Empty).Content);

        // The OS cannot deny listing deterministically for the test user everywhere, so enumeration is injected.
        var result = FhirConnectRepository.LoadDirectory(_root, null, DenyDirectoriesNamed("locked"));

        result.Issues.Select(i => (i.Severity, i.Code, i.File, i.Line, i.Column)).ShouldBe([
            (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FileUnreadable, "locked", 1, 1),
            (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FileUnreadable, "open/nested/locked", 1, 1),
        ]);
        result.Issues[0].Message.ShouldContain("could not be listed");
        result.Repository.Models.Keys.ShouldBe(["OBSERVATION.a", "OBSERVATION.c"]);
    }

    [Fact]
    public void GivenChildDirectoryWhoseListingFailsPartWay_WhenLoadingTheDirectory_ThenListedEntriesAreKeptAndTheDirectoryIsReportedAsPartlyListed()
    {
        Write("a.yml", MappingFiles.ModelFile("OBSERVATION.a", string.Empty).Content);
        Write("partial/b.yml", MappingFiles.ModelFile("OBSERVATION.b", string.Empty).Content);
        Write("partial/c.yml", MappingFiles.ModelFile("OBSERVATION.c", string.Empty).Content);
        FailingListing? listing = null;

        var result = FhirConnectRepository.LoadDirectory(_root, null, directory =>
        {
            if (directory.Name != "partial")
            {
                return directory.EnumerateFileSystemInfos();
            }

            listing = new FailingListing([new FileInfo(Path.Combine(directory.FullName, "b.yml"))], new IOException("the network share went away"));
            return listing;
        });

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.File).ShouldBe((FhirConnectIssueCodes.FileUnreadable, "partial"));
        issue.Message.ShouldContain("partly listed");
        issue.Message.ShouldContain("1 entry");
        result.Repository.Models.Keys.ShouldBe(["OBSERVATION.a", "OBSERVATION.b"]);
        listing.ShouldNotBeNull().Disposed.ShouldBeTrue();
    }

    [Fact]
    public void GivenChildDirectoryWhoseFirstListingStepFails_WhenLoadingTheDirectory_ThenTheListingIsDisposed()
    {
        Write("locked/b.yml", MappingFiles.ModelFile("OBSERVATION.b", string.Empty).Content);
        FailingListing? listing = null;

        var result = FhirConnectRepository.LoadDirectory(_root, null, directory =>
            directory.Name == "locked"
                ? listing = new FailingListing([], new UnauthorizedAccessException("denied"))
                : directory.EnumerateFileSystemInfos());

        result.Issues.ShouldHaveSingleItem().Message.ShouldContain("could not be listed");
        listing.ShouldNotBeNull().Disposed.ShouldBeTrue();
    }

    [Fact]
    public void GivenRootThatCannotBeListed_WhenLoadingTheDirectory_ThenTheFailurePropagates()
    {
        Should.Throw<UnauthorizedAccessException>(() => FhirConnectRepository.LoadDirectory(_root, null, DenyDirectoriesNamed(Path.GetFileName(_root))));
    }

    [Fact]
    public void GivenMissingDirectory_WhenLoading_ThenDirectoryNotFound()
    {
        Should.Throw<DirectoryNotFoundException>(() => FhirConnectRepository.LoadDirectory(Path.Combine(_root, "missing")));
    }

    private static Func<DirectoryInfo, IEnumerable<FileSystemInfo>> DenyDirectoriesNamed(string name) =>
        directory => directory.Name == name
            ? throw new UnauthorizedAccessException($"Access to the path '{directory.FullName}' is denied.")
            : directory.EnumerateFileSystemInfos();

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine([_root, .. relativePath.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
