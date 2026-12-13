// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.Ehrs;

public sealed class GetEhrHandlerTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenUnknownEhr_WhenGettingIt_ThenEhrNotFound()
    {
        var ehrId = Guid.Parse("0f8a3a43-60c7-4a25-9b4b-2a6b6b1bd4f9");

        OpenEhrResult<EhrView> result = await _app.GetEhr.HandleAsync(new GetEhrQuery(Tenant, ehrId), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    [Fact]
    public async Task GivenEhrWithSubject_WhenGettingBySubject_ThenThatEhrIsReturned()
    {
        var subject = new SubjectKey("patients", "p-1");
        await _app.CreateEhrAsync(Tenant);
        EhrView ehr = await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(subject));

        OpenEhrResult<EhrView> result = await _app.GetEhrBySubject.HandleAsync(
            new GetEhrBySubjectQuery(Tenant, new SubjectKey("patients", "p-1")), CancellationToken.None);

        result.Value.EhrId.ShouldBe(ehr.EhrId);
        result.Value.EhrStatus.Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    [Fact]
    public async Task GivenNoEhrForSubject_WhenGettingBySubject_ThenNotFound()
    {
        await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "p-1")));

        OpenEhrResult<EhrView> result = await _app.GetEhrBySubject.HandleAsync(
            new GetEhrBySubjectQuery(Tenant, new SubjectKey("other", "p-1")), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenSubjectMovedAwayAfterTheLookup_WhenGettingBySubject_ThenNotFoundRatherThanAnEhrOfAnotherSubject()
    {
        var subject = new SubjectKey("patients", "p-1");
        EhrView ehr = await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(subject));
        var subjects = new InterleavingSubjectLinkStore(_app.Store);
        subjects.AfterNextFind(async () =>
            (await _app.UpdateEhrStatus.HandleAsync(
                new UpdateEhrStatusCommand(
                    Tenant, ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "p-2")), AuditInput.Empty),
                CancellationToken.None)).IsSuccess.ShouldBeTrue());
        var handler = new GetEhrBySubjectHandler(subjects, _app.Store, _app.Store);

        OpenEhrResult<EhrView> result = await handler.HandleAsync(new GetEhrBySubjectQuery(Tenant, subject), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }
}