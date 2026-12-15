// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Everything is committed in tenant 1 and looked for from tenant 2 (and, for an EHR, the other way round). Where a
/// resource lives under an EHR, tenant 2 first gets an EHR with the same id, so a 404 can only be about the resource
/// and not about its missing EHR.
/// </summary>
[Trait("Category", "E2E")]
public sealed class TenantIsolationE2ETests
{
    private static OpenEhrClient TenantOne => E2EStack.Client(E2EStack.TenantOne);

    private static OpenEhrClient TenantTwo => E2EStack.Client(E2EStack.TenantTwo);

    [E2EFact]
    public async Task GivenEhrInTenantOne_WhenGetEhrFromTenantTwo_ThenNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync(E2EStack.TenantOne);

        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetEhrAsync(ehrId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetEhrStatusAsync(ehrId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenEhrInTenantTwo_WhenGetEhrFromTenantOne_ThenNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync(E2EStack.TenantTwo);

        (await TenantTwo.GetEhrAsync(ehrId)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantOne.GetEhrAsync(ehrId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenSubjectInTenantOne_WhenGetEhrBySubjectFromTenantTwo_ThenNotFound()
    {
        string subjectId = Guid.NewGuid().ToString();
        string subjectNamespace = "e2e-" + Guid.NewGuid().ToString("N");
        await TenantOne.CreateEhrAsync(E2EData.NewEhrStatus(subjectId, subjectNamespace));

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetEhrBySubjectAsync(subjectId, subjectNamespace));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenCompositionInTenantOne_WhenReadFromTenantTwoEhrWithSameId_ThenCompositionIsNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string versionUid = await E2EStack.CreateCompositionAsync(ehrId);
        string objectId = ObjectVersionId.Parse(versionUid).ObjectIdPart;
        await CreateSameEhrInTenantTwoAsync(ehrId);

        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetCompositionAsync(ehrId, versionUid))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetCompositionAsync(ehrId, objectId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetVersionedCompositionAsync(ehrId, objectId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetCompositionRevisionHistoryAsync(ehrId, objectId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await TenantOne.GetCompositionAsync(ehrId, versionUid)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [E2EFact]
    public async Task GivenContributionInTenantOne_WhenReadFromTenantTwoEhrWithSameId_ThenContributionIsNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        await E2EStack.EnsureTemplateAsync();
        string contributionUid = (await TenantOne.CreateContributionAsync(ehrId, E2EData.NewContribution(E2EData.NewComposition()))).ETag.ShouldNotBeNull();
        await CreateSameEhrInTenantTwoAsync(ehrId);

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetContributionAsync(ehrId, contributionUid));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await TenantOne.GetContributionAsync(ehrId, contributionUid)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [E2EFact]
    public async Task GivenCompositionInTenantOne_WhenQueryFromTenantTwoEhrWithSameId_ThenNoRows()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string versionUid = await E2EStack.CreateCompositionAsync(ehrId);
        await CreateSameEhrInTenantTwoAsync(ehrId);
        var parameters = new Dictionary<string, object> { ["ehr"] = ehrId, ["uid"] = versionUid };

        OpenEhrResponse<OpenEhrResultSet> scoped = await TenantTwo.ExecuteAqlAsync(
            new OpenEhrAqlQuery("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c") { EhrId = ehrId });
        OpenEhrResponse<OpenEhrResultSet> byEhr = await TenantTwo.ExecuteAqlAsync(new OpenEhrAqlQuery(
            "SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr") { Parameters = parameters });
        OpenEhrResponse<OpenEhrResultSet> byUid = await TenantTwo.ExecuteAqlAsync(new OpenEhrAqlQuery(
            "SELECT c/uid/value FROM COMPOSITION c WHERE c/uid/value = $uid") { Parameters = parameters });

        scoped.Value.Rows.ShouldBeEmpty();
        byEhr.Value.Rows.ShouldBeEmpty();
        byUid.Value.Rows.ShouldBeEmpty();
        OpenEhrResponse<OpenEhrResultSet> sameQueryInTenantOne = await TenantOne.ExecuteAqlAsync(new OpenEhrAqlQuery(
            "SELECT c/uid/value FROM COMPOSITION c WHERE c/uid/value = $uid") { Parameters = parameters });
        sameQueryInTenantOne.Value.Rows.Count.ShouldBe(1);
    }

    [E2EFact]
    public async Task GivenEhrOnlyInTenantOne_WhenQueryScopedToItFromTenantTwo_ThenNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync();

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => TenantTwo.ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c") { EhrId = ehrId }));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenThisRunsTemplateInTenantOne_WhenGetOrListFromTenantTwo_ThenItIsNotThere()
    {
        await E2EStack.EnsureTemplateAsync();

        (await TenantOne.GetTemplateAsync(E2EData.TemplateId)).StatusCode.ShouldBe(HttpStatusCode.OK);
        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetTemplateAsync(E2EData.TemplateId));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await TenantTwo.ListTemplatesAsync()).Value.ShouldNotContain(t => t.TemplateId == E2EData.TemplateId);
    }

    // The EHR existing in tenant 2 proves that a 404 for anything under it is about that resource, not about the EHR.
    private static async Task CreateSameEhrInTenantTwoAsync(string ehrId)
    {
        OpenEhrWriteResponse<Ehr> created = await TenantTwo.CreateEhrWithIdAsync(ehrId);
        created.ETag.ShouldBe(ehrId);
        (await TenantTwo.GetEhrAsync(ehrId)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
