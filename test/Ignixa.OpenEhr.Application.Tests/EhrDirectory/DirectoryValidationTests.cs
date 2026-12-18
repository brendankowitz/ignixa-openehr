// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// The content rules of a directory write, create and update alike: the RM validator, the directory rules (folder names
/// and items) and the bounds, all content errors (<see cref="OpenEhrProblem.Unprocessable"/>), with fixed diagnostics at
/// index paths that never quote a name or id, and nothing committed.
/// </summary>
public sealed class DirectoryValidationTests
{
    private const string Secret = "patient-name-Jane";
    private readonly DirectoryHarness _directory = new();

    [Fact]
    public async Task GivenFolderNamesWithASlash_WhenCreated_ThenEachIsReportedAtItsIndexPath()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = DirectoryHarness.Folder(
            "a/b",
            DirectoryHarness.Folder("fine"),
            DirectoryHarness.Folder("ok", DirectoryHarness.Folder("/"), DirectoryHarness.Folder($"{Secret}/x")));

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        await ShouldBeRefusedAsync(result, ehr.EhrId,
        [
            "/name/value: A folder name must not contain '/'.",
            "/folders[1]/folders[0]/name/value: A folder name must not contain '/'.",
            "/folders[1]/folders[1]/name/value: A folder name must not contain '/'.",
        ]);
    }

    [Fact]
    public async Task GivenBlankFolderNames_WhenCreated_ThenTheRmValidatorReportsEachAtItsIndexPath()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = DirectoryHarness.Folder(
            "root", DirectoryHarness.Folder("  "), DirectoryHarness.Folder("ok", DirectoryHarness.Folder(string.Empty)));

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        await ShouldBeRefusedAsync(result, ehr.EhrId,
        [
            "/folders[0]/name/value: Attribute 'value' of DV_TEXT must not be empty or whitespace.",
            "/folders[1]/folders[0]/name/value: Attribute 'value' of DV_TEXT must not be empty or whitespace.",
        ]);
    }

    [Fact]
    public async Task GivenMissingSubFoldersOrItems_WhenCreated_ThenTheyAreRefusedAndNothingIsCommitted()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder withMissingFolder = DirectoryHarness.Folder("root");
        withMissingFolder.Folders = [DirectoryHarness.Folder("a"), null!];
        Folder withMissingItem = DirectoryHarness.Folder("root");
        withMissingItem.Items = [DirectoryHarness.Item(), null!];

        OpenEhrResult<VersionView> missingFolder = await _directory.CreateAsync(ehr.EhrId, withMissingFolder);
        OpenEhrResult<VersionView> missingItem = await _directory.CreateAsync(ehr.EhrId, withMissingItem);

        missingFolder.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/folders[1]: the content cannot be represented in canonical JSON."]);
        missingItem.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/items[1]: the content cannot be represented in canonical JSON."]);
        (await _directory.App.Store.GetDirectoryUidAsync(DirectoryHarness.Tenant, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenSiblingFoldersWithTheSameName_WhenCreated_ThenTheRepeatIsReportedButNamesDifferingInCaseAreDistinct()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = DirectoryHarness.Folder(
            "root",
            DirectoryHarness.Folder(Secret),
            DirectoryHarness.Folder(Secret.ToUpperInvariant()),
            DirectoryHarness.Folder(Secret, DirectoryHarness.Folder(Secret)));

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        await ShouldBeRefusedAsync(result, ehr.EhrId, ["/folders[2]/name/value: Another folder of the same parent folder has this name."]);
    }

    [Fact]
    public async Task GivenItemsWithAnEmptyNamespaceTypeOrId_WhenCreated_ThenTheRmValidatorReportsEach()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = DirectoryHarness.Folder("root", DirectoryHarness.Folder("sub"));
        ObjectRef emptyNamespace = DirectoryHarness.Item(Secret);
        emptyNamespace.Namespace = string.Empty;
        ObjectRef emptyType = DirectoryHarness.Item(Secret);
        emptyType.Type = string.Empty;
        folder.Items = [DirectoryHarness.Item(), emptyNamespace];
        folder.Folders![0].Items = [emptyType, DirectoryHarness.Item(string.Empty)];

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        await ShouldBeRefusedAsync(result, ehr.EhrId,
        [
            "/items[1]/namespace: Attribute 'namespace' of OBJECT_REF must not be empty or whitespace.",
            "/folders[0]/items[0]/type: Attribute 'type' of OBJECT_REF must not be empty or whitespace.",
            "/folders[0]/items[1]/id/value: Attribute 'value' of HIER_OBJECT_ID is not a valid HIER_OBJECT_ID (root[::extension]).",
        ]);
    }

    [Fact]
    public async Task GivenAFolderThatBreaksAnRmRule_WhenCreated_ThenTheRmErrorIsReportedAndNotTheDirectoryRules()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = DirectoryHarness.Folder("root");
        folder.Name = null;

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.ShouldNotBeEmpty();
        errors.ShouldAllBe(error => !error.Contains("folder name", StringComparison.Ordinal));
        (await _directory.App.Store.GetDirectoryUidAsync(DirectoryHarness.Tenant, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenManyBrokenRules_WhenCreated_ThenAtMostOneHundredAreListedAndOneSentenceSaysMoreAreNot()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = DirectoryHarness.Folder("root");
        folder.Items = [.. Enumerable.Range(0, 150).Select(_ => DirectoryHarness.Item(string.Empty))];

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.Count.ShouldBe(101);
        errors[99].ShouldStartWith("/items[99]/");
        errors[100].ShouldBe("/: Further errors are not listed.");
    }

    [Fact]
    public async Task GivenAFolderDeeperThanTheBound_WhenCreated_ThenTheDepthBoundIsReported()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        _directory.Guardrails.MaxDepth = 3;

        OpenEhrResult<VersionView> atBound = await _directory.CreateAsync(ehr.EhrId, Chain(3));
        OpenEhrResult<VersionView> overBound = await _directory.UpdateAsync(ehr.EhrId, atBound.Value.Uid.Value!, Chain(4));

        overBound.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/: The directory is nested deeper than 3 folders."]);
    }

    [Fact]
    public async Task GivenAFolderWithMoreItemsThanTheBound_WhenCreated_ThenTheItemBoundIsReported()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        _directory.Guardrails.MaxItemsPerFolder = 2;
        Folder folder = DirectoryHarness.Folder("root", DirectoryHarness.Folder("two"), DirectoryHarness.Folder("three"));
        folder.Folders![0].Items = [DirectoryHarness.Item(), DirectoryHarness.Item()];
        folder.Folders[1].Items = [DirectoryHarness.Item(), DirectoryHarness.Item(), DirectoryHarness.Item()];

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        await ShouldBeRefusedAsync(result, ehr.EhrId, ["/: A folder holds more than 2 items."]);
    }

    [Fact]
    public async Task GivenMoreFoldersThanTheBoundCountingTheRoot_WhenCreated_ThenTheFolderBoundIsReported()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        _directory.Guardrails.MaxFolders = 3;
        Folder atBound = DirectoryHarness.Folder("root", DirectoryHarness.Folder("a"), DirectoryHarness.Folder("b"));
        Folder overBound = DirectoryHarness.Folder("root", DirectoryHarness.Folder("a", DirectoryHarness.Folder("c")), DirectoryHarness.Folder("b"));

        OpenEhrResult<VersionView> created = await _directory.CreateAsync(ehr.EhrId, atBound);
        OpenEhrResult<VersionView> refused = await _directory.UpdateAsync(ehr.EhrId, created.Value.Uid.Value!, overBound);

        refused.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(["/: The directory holds more than 3 folders."]);
    }

    [Fact]
    public async Task GivenAFolderThatContainsItself_WhenCreated_ThenABoundIsReportedBeforeTheFolderIsCopied()
    {
        // Serialising a cycle would never end, so the refusal shows the bounds are checked on the caller's object first.
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = DirectoryHarness.Folder("root");
        folder.Folders = [folder];

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith("/: The directory ");
    }

    [Fact]
    public async Task GivenOneFolderWithManySubFolders_WhenCreated_ThenTheFolderBoundIsReportedWithoutVisitingThem()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        var shared = DirectoryHarness.Folder("same");
        Folder folder = DirectoryHarness.Folder("root");
        folder.Folders = [.. Enumerable.Repeat(shared, 100_000)];

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(ehr.EhrId, folder);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(["/: The directory holds more than 1000 folders."]);
    }

    [Fact]
    public async Task GivenAnInvalidAuditAndAnInvalidFolder_WhenCreated_ThenInvalidListsTheRequestErrorsFirst()
    {
        EhrView ehr = await _directory.CreateEhrAsync();

        OpenEhrResult<VersionView> result = await _directory.CreateAsync(
            ehr.EhrId, DirectoryHarness.Folder("a/b"), ApplicationHarness.ChangeType("251"));

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(2);
        errors[^1].ShouldBe("/name/value: A folder name must not contain '/'.");
    }

    // Every diagnostic is a fixed sentence: the submitted names and ids are never quoted.
    private async Task ShouldBeRefusedAsync(OpenEhrResult<VersionView> result, Guid ehrId, string[] expected)
    {
        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.ShouldBe(expected);
        errors.ShouldAllBe(error => !error.Contains(Secret, StringComparison.OrdinalIgnoreCase));
        (await _directory.App.Store.GetDirectoryUidAsync(DirectoryHarness.Tenant, ehrId, CancellationToken.None)).ShouldBeNull();
    }

    // A root with depth - 1 nested sub-folders, one per level.
    private static Folder Chain(int depth)
    {
        Folder root = DirectoryHarness.Folder("level-1");
        Folder current = root;
        for (int level = 2; level <= depth; level++)
        {
            Folder child = DirectoryHarness.Folder($"level-{level}");
            current.Folders = [child];
            current = child;
        }

        return root;
    }
}
