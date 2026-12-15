// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class ContributionE2ETests
{
    private static OpenEhrClient Client => E2EStack.Client(E2EStack.TenantOne);

    [E2EFact]
    public async Task GivenOneCompositionVersion_WhenCommitContribution_ThenContributionAndVersionAreReadable()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        await E2EStack.EnsureTemplateAsync();

        OpenEhrWriteResponse<Contribution> created = await Client.CreateContributionAsync(ehrId, E2EData.NewContribution(E2EData.NewComposition()));

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        string contributionUid = created.ETag.ShouldNotBeNull();
        Guid.TryParse(contributionUid, out _).ShouldBeTrue();
        Contribution read = (await Client.GetContributionAsync(ehrId, contributionUid)).Value;
        read.Uid.ShouldNotBeNull().Value.ShouldBe(contributionUid);
        ObjectRef versionRef = read.Versions.ShouldNotBeNull().ShouldHaveSingleItem();
        versionRef.Type.ShouldBe("COMPOSITION");
        string versionUid = versionRef.Id.ShouldNotBeNull().Value.ShouldNotBeNull();
        ObjectVersionId.Parse(versionUid).TrunkVersion.ShouldBe(1);
        OpenEhrResponse<Composition?> composition = await Client.GetCompositionAsync(ehrId, versionUid);
        composition.Value.ShouldNotBeNull().Name.ShouldNotBeNull().Value.ShouldBe(E2EData.CompositionName);
    }

    [E2EFact]
    public async Task GivenUnknownContributionUid_WhenGetContribution_ThenNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync();

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => Client.GetContributionAsync(ehrId, Guid.NewGuid().ToString()));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
