// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class EhrStatusE2ETests
{
    private static OpenEhrClient Client => E2EStack.Client(E2EStack.TenantOne);

    [E2EFact]
    public async Task GivenNewEhr_WhenGetEhrStatus_ThenReturnsDefaultStatusAtFirstVersion()
    {
        string ehrId = await E2EStack.CreateEhrAsync();

        OpenEhrResponse<EhrStatus> status = await Client.GetEhrStatusAsync(ehrId);

        status.StatusCode.ShouldBe(HttpStatusCode.OK);
        status.Value.IsQueryable.ShouldBeTrue();
        status.Value.IsModifiable.ShouldBeTrue();
        ObjectVersionId.Parse(status.ETag.ShouldNotBeNull()).TrunkVersion.ShouldBe(1);
    }

    [E2EFact]
    public async Task GivenCurrentVersion_WhenUpdateEhrStatusWithIfMatch_ThenNewVersionIsCurrent()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        OpenEhrResponse<EhrStatus> current = await Client.GetEhrStatusAsync(ehrId);
        string firstVersion = current.ETag.ShouldNotBeNull();
        EhrStatus changed = current.Value;
        changed.IsQueryable = false;

        OpenEhrWriteResponse<EhrStatus> updated = await Client.UpdateEhrStatusAsync(ehrId, firstVersion, changed);

        string secondVersion = updated.ETag.ShouldNotBeNull();
        ObjectVersionId.Parse(secondVersion).TrunkVersion.ShouldBe(2);
        ObjectVersionId.Parse(secondVersion).ObjectIdPart.ShouldBe(ObjectVersionId.Parse(firstVersion).ObjectIdPart);
        OpenEhrResponse<EhrStatus> latest = await Client.GetEhrStatusAsync(ehrId);
        latest.ETag.ShouldBe(secondVersion);
        latest.Value.IsQueryable.ShouldBeFalse();
        (await Client.GetEhrStatusByVersionAsync(ehrId, firstVersion)).Value.IsQueryable.ShouldBeTrue();
    }

    [E2EFact]
    public async Task GivenStaleVersion_WhenUpdateEhrStatus_ThenPreconditionFailedCarriesCurrentVersion()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        OpenEhrResponse<EhrStatus> current = await Client.GetEhrStatusAsync(ehrId);
        string firstVersion = current.ETag.ShouldNotBeNull();
        string secondVersion = (await Client.UpdateEhrStatusAsync(ehrId, firstVersion, current.Value)).ETag.ShouldNotBeNull();

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => Client.UpdateEhrStatusAsync(ehrId, firstVersion, current.Value));

        failure.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        failure.ETag.ShouldBe(secondVersion);
    }
}
