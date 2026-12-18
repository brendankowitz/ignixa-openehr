// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// The CNF DIRECTORY test data (<c>robot/_resources/test_data_sets/directory</c>): every FOLDER the conformance suite
/// creates is accepted, and its update sequence (an empty directory, then sub-folders, then items) commits version after
/// version, with the <c>path</c> lookup finding the folders it adds.
/// </summary>
public sealed class CnfDirectoryTests
{
    private readonly DirectoryHarness _directory = new();

    public static TheoryData<string> Directories =>
    [
        "empty_directory",
        "empty_directory_items",
        "empty_directory_with_details",
        "empty_directory_with_details_items",
        "subfolders_in_directory",
        "subfolders_in_directory_items",
        "subfolders_in_directory_with_details",
        "subfolders_in_directory_with_details_items",
    ];

    [Theory]
    [MemberData(nameof(Directories))]
    public async Task GivenACnfDirectory_WhenCreated_ThenItIsCommittedAndReadBack(string name)
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = CnfFixtures.DirectoryFolder(name);

        VersionView created = (await _directory.CreateAsync(ehr.EhrId, folder)).Value;

        Folder stored = (await _directory.GetAsync(ehr.EhrId)).Value.Folder.ShouldNotBeNull();
        stored.Uid!.Value.ShouldBe(created.Uid.Value);
        stored.Name!.Value.ShouldBe(folder.Name!.Value);
        (stored.Folders?.Count ?? 0).ShouldBe(folder.Folders?.Count ?? 0);
        (stored.Items?.Count ?? 0).ShouldBe(folder.Items?.Count ?? 0);
    }

    [Fact]
    public async Task GivenTheCnfUpdateSequence_WhenEachStepUpdatesTheLatest_ThenEveryVersionCommitsAndItsPathsResolve()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        VersionView latest = (await _directory.CreateAsync(ehr.EhrId, CnfFixtures.DirectoryFolder("update/1_create_empty_directory"))).Value;

        foreach (string step in (string[])["update/2_add_subfolders", "update/3_add_items"])
        {
            latest = (await _directory.UpdateAsync(ehr.EhrId, latest.Uid.Value!, CnfFixtures.DirectoryFolder(step))).Value;
        }

        latest.Uid.TrunkVersion.ShouldBe(3);
        Folder family = (await _directory.GetAsync(ehr.EhrId, path: "history/family")).Value.Folder.ShouldNotBeNull();
        family.Items.ShouldNotBeNull().ShouldHaveSingleItem().Id!.Value.ShouldBe("d936409e-901f-4994-8d33-ed104d46015b");
    }
}
