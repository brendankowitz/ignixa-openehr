// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.Ehrs;

/// <summary>A subject identifies a patient, so no problem message may name its id or namespace.</summary>
public sealed class SubjectPrivacyTests
{
    private const string PatientNamespace = "nz.health.nhi";
    private const string PatientId = "ZZZ9999";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly SubjectKey Patient = new(PatientNamespace, PatientId);
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenNoEhrForTheSubject_WhenGettingBySubject_ThenTheMessageDoesNotNameTheSubject()
    {
        OpenEhrResult<EhrView> result = await _app.GetEhrBySubject.HandleAsync(
            new GetEhrBySubjectQuery(Tenant, Patient), CancellationToken.None);

        ShouldNotNameThePatient(result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message);
    }

    [Fact]
    public async Task GivenSubjectWithAnEhr_WhenCreatingAnotherEhrForIt_ThenTheMessageDoesNotNameTheSubject()
    {
        await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(Patient));

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(Tenant, OpenEhrTestRm.EhrStatus(Patient), AuditInput.Empty), CancellationToken.None);

        ShouldNotNameThePatient(result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message);
    }

    [Fact]
    public async Task GivenSubjectWithAnEhr_WhenAnotherEhrStatusIsUpdatedToIt_ThenTheMessagesDoNotNameTheSubject()
    {
        await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(Patient));
        EhrView other = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> update = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, other.EhrId, other.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(Patient), AuditInput.Empty),
            CancellationToken.None);
        OpenEhrResult<ContributionView> contribution = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                other.EhrId,
                [new ContributionVersionInput(OpenEhrTestRm.EhrStatus(Patient), other.EhrStatus.Uid, ApplicationHarness.ChangeType("251"))],
                AuditInput.Empty),
            CancellationToken.None);

        ShouldNotNameThePatient(update.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message);
        ShouldNotNameThePatient(contribution.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message);
    }

    private static void ShouldNotNameThePatient(string message)
    {
        message.ShouldNotContain(PatientId);
        message.ShouldNotContain(PatientNamespace);
    }
}
