// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// A command reads its tenant's system id once: the uid the template check validates, the uid stored and every audit's
/// system_id use that one answer, even from a provider whose answer changes between calls.
/// </summary>
public sealed class SystemIdSnapshotTests
{
    private const string TemplateId = "ignixa_uid_system.en.v1";
    private const string First = "system-one";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenProviderAnsweringDifferentlyPerCall_WhenCreatingAComposition_ThenTheValidatedAndStoredUidAndTheAuditUseTheFirstAnswer()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(First);
        var systemIds = new SequenceSystemIdProvider(First, "system-two");
        var handler = new CreateCompositionHandler(_app.Store, _app.Store, _app.UnitOfWork, systemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, Named(), AuditInput.Empty), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
        result.Value.Uid.CreatingSystemId.ShouldBe(First);
        result.Value.CommitAudit.SystemId.ShouldBe(First);
        VersionView stored = (await _app.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, result.Value.Uid.ObjectIdPart, null), CancellationToken.None)).Value;
        stored.Data.ShouldNotBeNull().Uid.ShouldNotBeNull().Value.ShouldBe(result.Value.Uid.Value);
        stored.CommitAudit.SystemId.ShouldBe(First);
        systemIds.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task GivenProviderAnsweringDifferentlyPerCall_WhenCommittingAContributionOfTwoCompositions_ThenEveryUidAndAuditUseTheFirstAnswer()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(First);
        var systemIds = new SequenceSystemIdProvider(First, "system-two", "system-three");
        var handler = new CommitContributionHandler(
            _app.Store, _app.Store, _app.Store, _app.UnitOfWork, systemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);

        OpenEhrResult<ContributionView> result = await handler.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(Named(), null, ApplicationHarness.ChangeType("249")),
                    new ContributionVersionInput(Named(), null, ApplicationHarness.ChangeType("249")),
                ],
                AuditInput.Empty),
            CancellationToken.None);

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
        result.Value.Audit.SystemId.ShouldBe(First);
        result.Value.Versions.Select(v => v.Uid.CreatingSystemId).ShouldBe([First, First]);
        systemIds.Calls.ShouldBe(1);
    }

    // The control: the template does judge the uid's system id, so the tests above show which answer it was given.
    [Fact]
    public async Task GivenTemplatePinningAnotherSystemId_WhenCreatingAComposition_ThenUnprocessableAtTheUid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync("system-two");
        var handler = new CreateCompositionHandler(
            _app.Store, _app.Store, _app.UnitOfWork, new SequenceSystemIdProvider(First, "system-two"), _app.Options, _app.Time, _app.Templates, _app.CodeMemberships);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, Named(), AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/uid/value: The value does not satisfy the OPT primitive constraint. (primitive)"]);
    }

    // An update's uid is the next trunk version of the object the preceding version names, in the lower-case D form,
    // created by this command's system id, not the preceding version's: the template (which admits only lower-case hex)
    // validates that uid, and it is the one stored.
    [Fact]
    public async Task GivenUpperCasePrecedingVersionOfAnotherSystem_WhenUpdatingAComposition_ThenTheValidatedAndStoredUidIsTheNextVersionOfThisSystem()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        await ProvisionAsync(First, version: 2);
        var systemIds = new SequenceSystemIdProvider(First, "system-two");
        var handler = new UpdateCompositionHandler(_app.Store, _app.Store, _app.UnitOfWork, systemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), ApplicationHarness.WithUpperCaseObjectId(first.Uid), Named(), AuditInput.Empty),
            CancellationToken.None);

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
        first.Uid.CreatingSystemId.ShouldNotBe(First);
        result.Value.Uid.Value.ShouldBe($"{first.Uid.ObjectIdPart}::{First}::2");
        VersionView stored = (await _app.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, first.Uid.ObjectIdPart, null), CancellationToken.None)).Value;
        stored.Data.ShouldNotBeNull().Uid.ShouldNotBeNull().Value.ShouldBe(result.Value.Uid.Value);
        systemIds.Calls.ShouldBe(1);
    }

    private static Composition Named()
    {
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = TemplateId };
        return composition;
    }

    // The test template with COMPOSITION.uid required to be trunk version `version` created by systemId.
    private async Task ProvisionAsync(string systemId, int version = 1)
    {
        string interval = OptText.Interval(1, 1);
        string xml = OptText.TestTemplate(
            TemplateId,
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>uid</rm_attribute_name><existence>{interval}</existence>"
            + $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>OBJECT_VERSION_ID</rm_type_name><occurrences>{interval}</occurrences><node_id/>"
            + $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>value</rm_attribute_name><existence>{interval}</existence>"
            + $"<children xsi:type=\"C_PRIMITIVE_OBJECT\"><rm_type_name>STRING</rm_type_name><occurrences>{interval}</occurrences><node_id/>"
            + $"<item xsi:type=\"C_STRING\"><pattern>[0-9a-f-]+::{systemId}::{version}</pattern></item></children></attributes></children></attributes>");
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, xml), CancellationToken.None)).IsSuccess.ShouldBeTrue();
    }
}
