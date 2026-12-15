// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>Everything is committed in tenant 1 and looked for from tenant 2 (and, for an EHR, the other way round).</summary>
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
    public async Task GivenCompositionInTenantOne_WhenReadFromTenantTwo_ThenNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string versionUid = await E2EStack.CreateCompositionAsync(ehrId);
        string objectId = ObjectVersionId.Parse(versionUid).ObjectIdPart;

        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetCompositionAsync(ehrId, versionUid))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetCompositionAsync(ehrId, objectId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetCompositionRevisionHistoryAsync(ehrId, objectId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenContributionInTenantOne_WhenReadFromTenantTwo_ThenNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        await E2EStack.EnsureTemplateAsync();
        string contributionUid = (await TenantOne.CreateContributionAsync(ehrId, E2EData.NewContribution(E2EData.NewComposition()))).ETag.ShouldNotBeNull();

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetContributionAsync(ehrId, contributionUid));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenCompositionInTenantOne_WhenQueryFromTenantTwo_ThenScopedQueryIsNotFoundAndUnscopedQueriesFindNothing()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string versionUid = await E2EStack.CreateCompositionAsync(ehrId);
        var parameters = new Dictionary<string, object> { ["ehr"] = ehrId, ["uid"] = versionUid };

        OpenEhrApiException scoped = await Should.ThrowAsync<OpenEhrApiException>(
            () => TenantTwo.ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c") { EhrId = ehrId }));
        OpenEhrResponse<OpenEhrResultSet> byEhr = await TenantTwo.ExecuteAqlAsync(new OpenEhrAqlQuery(
            "SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr") { Parameters = parameters });
        OpenEhrResponse<OpenEhrResultSet> byUid = await TenantTwo.ExecuteAqlAsync(new OpenEhrAqlQuery(
            "SELECT c/uid/value FROM COMPOSITION c WHERE c/uid/value = $uid") { Parameters = parameters });

        scoped.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        byEhr.Value.Rows.ShouldBeEmpty();
        byUid.Value.Rows.ShouldBeEmpty();
        OpenEhrResponse<OpenEhrResultSet> sameQueryInTenantOne = await TenantOne.ExecuteAqlAsync(new OpenEhrAqlQuery(
            "SELECT c/uid/value FROM COMPOSITION c WHERE c/uid/value = $uid") { Parameters = parameters });
        sameQueryInTenantOne.Value.Rows.Count.ShouldBe(1);
    }

    [E2EFact]
    public async Task GivenTemplateInTenantOne_WhenGetOrListFromTenantTwo_ThenItIsNotThere()
    {
        await E2EStack.EnsureTemplateAsync();

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(() => TenantTwo.GetTemplateAsync(E2EData.TemplateId));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await TenantTwo.ListTemplatesAsync()).Value.ShouldNotContain(t => t.TemplateId == E2EData.TemplateId);
    }
}
