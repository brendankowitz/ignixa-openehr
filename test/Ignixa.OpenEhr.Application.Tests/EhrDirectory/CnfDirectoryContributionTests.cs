// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// The CNF FOLDER contributions (<c>contributions/valid/minimal/folder.contribution.*.json</c>, conformance NE-023), read
/// as the Api's contribution parser reads them. The creation commits the EHR's directory. The modification is fixture
/// exception M1-F32: its change type is coded 249 (creation) under the value "modification", and its
/// <c>preceding_version_uid</c> is present with an empty value, so by the spec's rules it is a creation that names a
/// preceding version, which is invalid input; it is not worked around.
/// </summary>
public sealed class CnfDirectoryContributionTests
{
    private static readonly TenantId Tenant = DirectoryHarness.Tenant;
    private readonly DirectoryHarness _directory = new();

    [Fact]
    public async Task GivenTheCnfFolderCreationContribution_WhenCommitted_ThenItCreatesTheEhrsDirectory()
    {
        EhrView ehr = await _directory.CreateEhrAsync();

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, "folder.contribution.creation");

        ContributionVersionRef version = result.Value.Versions.ShouldHaveSingleItem();
        version.Kind.ShouldBe(VersionedObjectKind.Folder);
        Folder folder = (await _directory.GetAsync(ehr.EhrId)).Value.Folder.ShouldNotBeNull();
        folder.Uid!.Value.ShouldBe(version.Uid.Value);
        folder.Name!.Value.ShouldBe("root");
    }

    [Fact]
    public void GivenTheCnfFolderModificationContribution_WhenReadAsTheApiReadsIt_ThenItIsACreationWithAnEmptyPrecedingVersionUid()
    {
        (_, ContributionVersionInput[] versions) = CnfFixtures.FolderContribution("folder.contribution.modification");

        ContributionVersionInput version = versions.ShouldHaveSingleItem();
        version.Audit.ChangeType.ShouldNotBeNull().Value.ShouldBe("modification");
        version.Audit.ChangeType.DefiningCode!.CodeString.ShouldBe(OpenEhrTerms.Creation);
        version.PrecedingVersionUid.ShouldNotBeNull().Value.ShouldBe(string.Empty);
        version.Data.ShouldBeOfType<Folder>();
    }

    [Fact]
    public async Task GivenTheCnfFolderModificationContributionAfterTheCreation_WhenCommitted_ThenInvalidAsACreationWithAPrecedingVersion()
    {
        // M1-F32: the CNF flow commits the creation first, so the EHR has a directory; the request error is found while
        // planning, before the store could answer the directory that already exists.
        EhrView ehr = await _directory.CreateEhrAsync();
        (await CommitAsync(ehr.EhrId, "folder.contribution.creation")).IsSuccess.ShouldBeTrue();
        int commits = _directory.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, "folder.contribution.modification");

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["versions[0]: A creation (change_type 249) has no preceding_version_uid."]);
        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, string fixture)
    {
        (AuditInput audit, ContributionVersionInput[] versions) = CnfFixtures.FolderContribution(fixture);
        return _directory.CommitContribution.HandleAsync(new CommitContributionCommand(Tenant, ehrId, versions, audit), CancellationToken.None);
    }
}
