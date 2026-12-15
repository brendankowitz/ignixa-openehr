// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class EhrE2ETests
{
    private static OpenEhrClient Client => E2EStack.Client(E2EStack.TenantOne);

    [E2EFact]
    public async Task GivenNoEhrId_WhenCreateEhr_ThenServerAssignsIdAndEhrIsReadable()
    {
        OpenEhrWriteResponse<Ehr> created = await Client.CreateEhrAsync(returnPreference: OpenEhrReturn.Representation);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        string ehrId = created.ETag.ShouldNotBeNull();
        Guid.TryParse(ehrId, out _).ShouldBeTrue();
        created.Representation.ShouldNotBeNull().EhrId.ShouldNotBeNull().Value.ShouldBe(ehrId);
        created.Location.ShouldNotBeNull().AbsolutePath.ShouldEndWith("/tenant/1/openehr/v1/ehr/" + ehrId);

        OpenEhrResponse<Ehr> read = await Client.GetEhrAsync(ehrId);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.Value.EhrId.ShouldNotBeNull().Value.ShouldBe(ehrId);
    }

    [E2EFact]
    public async Task GivenClientChosenEhrId_WhenCreateEhrWithId_ThenEhrHasThatId()
    {
        string ehrId = Guid.NewGuid().ToString();

        OpenEhrWriteResponse<Ehr> created = await Client.CreateEhrWithIdAsync(ehrId);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.ETag.ShouldBe(ehrId);
        (await Client.GetEhrAsync(ehrId)).Value.EhrId.ShouldNotBeNull().Value.ShouldBe(ehrId);
    }

    [E2EFact]
    public async Task GivenExistingEhrId_WhenCreateEhrWithSameId_ThenConflict()
    {
        string ehrId = Guid.NewGuid().ToString();
        await Client.CreateEhrWithIdAsync(ehrId);

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(() => Client.CreateEhrWithIdAsync(ehrId));

        failure.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [E2EFact]
    public async Task GivenEhrWithSubject_WhenGetEhrBySubject_ThenReturnsThatEhr()
    {
        string subjectId = Guid.NewGuid().ToString();
        string subjectNamespace = "e2e-" + Guid.NewGuid().ToString("N");
        string ehrId = (await Client.CreateEhrAsync(E2EData.NewEhrStatus(subjectId, subjectNamespace))).ETag.ShouldNotBeNull();

        OpenEhrResponse<Ehr> read = await Client.GetEhrBySubjectAsync(subjectId, subjectNamespace);

        read.Value.EhrId.ShouldNotBeNull().Value.ShouldBe(ehrId);
    }

    [E2EFact]
    public async Task GivenUnknownSubject_WhenGetEhrBySubject_ThenNotFound()
    {
        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => Client.GetEhrBySubjectAsync(Guid.NewGuid().ToString(), "e2e-" + Guid.NewGuid().ToString("N")));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenUnknownEhrId_WhenGetEhr_ThenNotFound()
    {
        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(() => Client.GetEhrAsync(Guid.NewGuid().ToString()));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
